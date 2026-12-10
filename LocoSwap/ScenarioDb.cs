using System.IO;
using System.Xml;
using Serilog;

namespace LocoSwap;

public static class ScenarioDb
{
    public enum State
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
    private static readonly Lock _dbLock = new();
    private static Dictionary<string, Dictionary<string, ScenarioCompletion>> scenarioDb =
        [];

    private static State _dbState = State.Init;
    public static State DbState
    {
        get { lock (_dbLock) { return _dbState; } }
        set { lock (_dbLock) { _dbState = value; } }
    }

    public static ScenarioCompletion GetScenarioDbInfos(string routeId, string scenarioId)
    {
        lock (_dbLock)
        {
            if (scenarioDb is not null &&
                scenarioDb.TryGetValue(routeId, out var scenarios) &&
                scenarios.TryGetValue(scenarioId, out var completion))
            {
                return completion;
            }
            return _dbState == State.Loaded ? ScenarioCompletion.NotInDB : ScenarioCompletion.Unknown;
        }
    }

    // Get all scenario completion status for one route, for the archiving feature
    public static Dictionary<string, ScenarioCompletion> getScenarioDbRouteInfos(string routeId)
    {
        lock (_dbLock)
        {
            if (scenarioDb is not null && scenarioDb.TryGetValue(routeId, out var scenarios))
            {
                return [with(scenarios)];
            }
            return [];
        }
    }

    public static void ParseScenarioDb()
    {
        Log.Debug("ParseScenarioDb invoked");
        lock (_dbLock)
        {
            if (_dbState == State.Loading)
            {
                Log.Debug("SDB Already loading : abort");
                return;
            }
            _dbState = State.Loading;
        }

        var newDb = new Dictionary<string, Dictionary<string, ScenarioCompletion>>();
        State newState = State.Error;

        string dbPath = Path.Combine(Properties.Settings.Default.TsPath, "Content", "SDBCache.bin");
        if (File.Exists(dbPath))
        {
            try
            {
                string xmlScenarioDbPath = TsSerializer.BinToXml(dbPath);
                try
                {
                    using (FileStream origStream = File.OpenRead(xmlScenarioDbPath))
                    using (CleanTextReader streamReader = new(origStream))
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
                            if (!newDb.TryGetValue(routeId, out var routeScenarios))
                            {
                                routeScenarios = [];
                                newDb[routeId] = routeScenarios;
                            }
                            routeScenarios[scenarioId] = parseCompletion(XReaderSDB.Value);
                        }
                    }
                    newState = State.Loaded;
                    try { File.Delete(xmlScenarioDbPath); } catch (Exception ex) { Log.Warning(ex, "Could not delete temporary SDB xml"); }
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Error parsing SDB xml");
                    newState = State.Error;
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Error reading SDB");
                newState = State.Error;
            }
        }
        else
        {
            Log.Debug("SDBCache.bin not found");
            newState = State.Error;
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

internal sealed class CleanTextReader(Stream stream) : StreamReader(stream, System.Text.Encoding.UTF8)
{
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
