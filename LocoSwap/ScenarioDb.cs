using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using Serilog;

namespace LocoSwap;
    public static class ScenarioDb
    {
        public enum DBState
        {
            Loading,
            Loaded,
            Error,
            Init
        }
        public enum ScenarioCompletion
        {
            CompletedSuccessfully,
            CompletedFailed,
            NotCompleted,
            NotInDB,
            Unknown
        }

        // Represents the scenario completion infos as found in the SDBCache.bin TS file
        // The first key is the route UUID, the second is the scenario UUID
        private static readonly object _dbLock = new object();
        private static Dictionary<string, Dictionary<string, ScenarioCompletion>> scenarioDb =
            new Dictionary<string, Dictionary<string, ScenarioCompletion>>();

        private static DBState _dbState = DBState.Init;
        public static DBState dbState
        {
            get { lock (_dbLock) { return _dbState; } }
            set { lock (_dbLock) { _dbState = value; } }
        }

        public static ScenarioCompletion getScenarioDbInfos(string routeId, string scenarioId)
        {
            lock (_dbLock)
            {
                if (scenarioDb is not null &&
                    scenarioDb.TryGetValue(routeId, out var scenarios) &&
                    scenarios.TryGetValue(scenarioId, out var completion))
                {
                    return completion;
                }
                return _dbState == DBState.Loaded ? ScenarioCompletion.NotInDB : ScenarioCompletion.Unknown;
            }
        }

        // Get all scenario completion status for one route, for the archiving feature
        public static Dictionary<string, ScenarioCompletion> getScenarioDbRouteInfos(string routeId)
        {
            lock (_dbLock)
            {
                if (scenarioDb is not null && scenarioDb.TryGetValue(routeId, out var scenarios))
                {
                    return new Dictionary<string, ScenarioCompletion>(scenarios);
                }
                return new Dictionary<string, ScenarioCompletion>();
            }
        }

        public static void ParseScenarioDb()
        {
            Log.Debug("ParseScenarioDb invoked");
            // Protect against concurrent runs (atomic check under lock)
            lock (_dbLock)
            {
                if (_dbState == DBState.Loading)
                {
                    Log.Debug("SDB Already loading : abort");
                    return;
                }
                _dbState = DBState.Loading;
            }

            var newDb = new Dictionary<string, Dictionary<string, ScenarioCompletion>>();
            DBState newState = DBState.Error;

            string dbPath = Path.Combine(Properties.Settings.Default.TsPath, "Content", "SDBCache.bin");
            if (File.Exists(dbPath))
            {
                try
                {
                    string xmlScenarioDbPath = TsSerializer.BinToXml(dbPath);
                    try
                    {
                        using (FileStream origStream = File.OpenRead(xmlScenarioDbPath))
                        using (CleanTextReader streamReader = new CleanTextReader(origStream))
                        using (XmlReader XReaderSDB = XmlReader.Create(streamReader))
                        {
                            // Browse scenarios
                            while (XReaderSDB.ReadToFollowing("sSDScenario"))
                            {
                                // Read route Id
                                XReaderSDB.ReadToFollowing("DevString");
                                XReaderSDB.Read();
                                string routeId = XReaderSDB.Value;

                                // Read scenario Id
                                XReaderSDB.ReadToFollowing("DevString");
                                XReaderSDB.Read();
                                string scenarioId = XReaderSDB.Value;

                                // Read completion status
                                XReaderSDB.ReadToFollowing("Completion");
                                XReaderSDB.Read();

                                // Add completion status to our internal DB
                                if (!newDb.ContainsKey(routeId))
                                {
                                    newDb[routeId] = new Dictionary<string, ScenarioCompletion>();
                                }
                                newDb[routeId][scenarioId] = parseCompletion(XReaderSDB.Value);
                            }
                        }
                        newState = DBState.Loaded;

                        // Uncompressed DB can be quite large, we delete it now instead of waiting for the next LocoSwap launch
                        try { File.Delete(xmlScenarioDbPath); } catch (Exception ex) { Log.Warning(ex, "Could not delete temporary SDB xml"); }
                    }
                    catch (Exception ex)
                    {
                        Log.Warning(ex, "Error parsing SDB xml");
                        newState = DBState.Error;
                    }
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Error reading SDB");
                    newState = DBState.Error;
                }
            }
            else
            {
                Log.Debug("SDBCache.bin not found");
                newState = DBState.Error;
            }

            lock (_dbLock)
            {
                scenarioDb = newDb;
                _dbState = newState;
            }
            Log.Debug("SDB has been read");
        }

        public static ScenarioCompletion parseCompletion(string input)
        {
            ScenarioCompletion parsedReturn = ScenarioCompletion.Unknown;

            switch (input)
            {
                case "NotCompleted":
                    parsedReturn = ScenarioCompletion.NotCompleted;
                    break;
                case "CompletedSuccessfully":
                    parsedReturn = ScenarioCompletion.CompletedSuccessfully;
                    break;
                case "CompletedFailed":
                    parsedReturn = ScenarioCompletion.CompletedFailed;
                    break;
            }
            return parsedReturn;
        }
    }



    /**
     * Thanks to https://stackoverflow.com/a/38155562, we have a nice XML cleaner
     */
    internal class CleanTextReader : StreamReader
    {
        public CleanTextReader(Stream stream) : base(stream, System.Text.Encoding.UTF8)
        {
        }

        public override int Read()
        {
            var val = base.Read();
            if (val == -1) return -1;
            return XmlConvert.IsXmlChar((char)val) ? val : ' ';
        }

        public override int Read(char[] buffer, int index, int count)
        {
            var ret = base.Read(buffer, index, count);

            for (int i = 0; i < ret; i++)
            {
                int idx = index + i;
                if (!XmlConvert.IsXmlChar(buffer[idx]))
                    buffer[idx] = ' ';
            }

            return ret;
        }

        public override int ReadBlock(char[] buffer, int index, int count)
        {
            var ret = base.ReadBlock(buffer, index, count);

            for (int i = 0; i < ret; i++)
            {
                int idx = index + i;
                if (!XmlConvert.IsXmlChar(buffer[idx]))
                    buffer[idx] = ' ';
            }

            return ret;
        }
    }
