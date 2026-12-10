using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;
using System.Xml.XPath;
using Serilog;

namespace LocoSwap;

public class Route : ModelBase
{
    private XDocument RouteProperties = new();
    private string _id = string.Empty;
    private string _name = string.Empty;
    private bool _isFavorite;
    public string Id
    {
        get => _id;
        set => SetProperty(ref _id, value);
    }
    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }
    public bool IsFavorite
    {
        get => _isFavorite;
        set => SetProperty(ref _isFavorite, value);
    }
    public string RouteDirectory
    {
        get
        {
            return GetRouteDirectory(Id);
        }
    }
    private bool _isArchived;
    public bool IsWorkshop { set; get; }
    public bool IsArchived
    {
        get => _isArchived; set
        {
            _isArchived = value;
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsArchived)));
        }
    }


    public Dictionary<string, ScenarioDb.ScenarioCompletion> LocalScenarioDb { get; } = [];

    public Route()
    {
        Id = "";
        Name = "Name not available";
    }

    public Route(string id)
    {
        Load(id);
    }

    public void Load(string id)
    {
        Id = id;

        string xmlPath = Path.Combine(RouteDirectory, "RouteProperties.xml");
        string xmlArchivedPath = Path.Combine(RouteDirectory, "RouteProperties.xml.LSoff");
        string xmlToLoad = "";

        if (File.Exists(xmlPath))
        {
            xmlToLoad = xmlPath;
        }
        else if (File.Exists(xmlArchivedPath))
        {
            xmlToLoad = xmlArchivedPath;
            IsArchived = true;
        }
        else
        {
            string apFileContainingRouteProperties = "";
            xmlToLoad = Path.Combine(Utilities.GetTempDir(), "RouteProperties.xml");
            Utilities.RemoveFile(xmlToLoad);

            string[] allowedExtensions = [".ap", ".ap.LSoff"];
            string[] apFiles = [.. Directory.GetFiles(RouteDirectory, "*", SearchOption.TopDirectoryOnly).Where(file => allowedExtensions.Any(file.EndsWith))];

            foreach (string apPath in apFiles)
            {
                try
                {
                    using ZipArchive zipFile = ZipFile.OpenRead(apPath);
                    try
                    {

                        ZipArchiveEntry? apEntry = zipFile.Entries.FirstOrDefault(entry => entry.FullName == "RouteProperties.xml");
                        if (apEntry is null) continue;
                        string extractPath = Path.Combine(Utilities.GetTempDir(), "RouteProperties.xml");
                        apEntry.ExtractToFile(extractPath, true);
                        apFileContainingRouteProperties = apPath;

                        IsArchived = apPath.EndsWith(".LSoff", StringComparison.OrdinalIgnoreCase);
                        break;
                    }
                    catch (Exception e)
                    {
                        Log.Error("Error while reading " + apPath + ", " + e.Message);
                    }
                }
                catch (Exception e)
                {
                    Log.Error("Could not unzip " + apPath + ", " + e.Message);
                }
            }
            if (string.IsNullOrEmpty(apFileContainingRouteProperties)) throw new FileNotFoundException("RouteProperties.xml not found for this route ID");
        }
        RouteProperties = XmlDocumentLoader.Load(xmlToLoad);

        XElement? displayName = RouteProperties.XPathSelectElement("/cRouteProperties/DisplayName/Localisation-cUserLocalisedString");
        Name = Utilities.DetermineDisplayName(displayName);

        XElement? workshopId = RouteProperties.XPathSelectElement("/cRouteProperties/WorkshopId");
        if (workshopId is not null)
        {
            IsWorkshop = workshopId.Value != "0";
        }

        IsFavorite = Properties.Settings.Default.FavoriteRoutes?.IndexOf(Id) >= 0;
        string dbPath = Path.Combine(RouteDirectory, "LocoSwap_ScenarioDb.xml");
        if (File.Exists(dbPath))
        {
            try
            {
                using FileStream fs = File.Open(dbPath, FileMode.Open);
                using XmlReader reader = XmlReader.Create(fs);
                XmlSerializer serializer = new(typeof(List<SerializableScenarioDb>));
                var listOfScenarioCompletionsFromLocalDb = (List<SerializableScenarioDb>?)serializer.Deserialize(reader) ?? [];

                foreach (SerializableScenarioDb scenarioCompletionFromLocalDb in listOfScenarioCompletionsFromLocalDb)
                {
                    LocalScenarioDb[scenarioCompletionFromLocalDb.Key] = ScenarioDb.parseCompletion(scenarioCompletionFromLocalDb.Value);
                }
            }
            catch (Exception e)
            {
                Log.Error("Couldn't read local scenario database, " + e.Message);
            }
        }
    }

    public static string GetRoutesDirectory()
    {
        return Path.Combine(Properties.Settings.Default.TsPath, "Content", "Routes");
    }

    public static string GetRouteDirectory(string routeId)
    {
        return Path.Combine(Properties.Settings.Default.TsPath, "Content\\Routes", routeId);
    }

    public static Route[] ListAllRoutes()
    {
        List<Route> ret = [];
        string[] routeDirectories = Directory.GetDirectories(GetRoutesDirectory());
        foreach (string directory in routeDirectories)
        {
            string id = new DirectoryInfo(directory).Name;
            try
            {
                ret.Add(new Route(id));
            }
            catch (Exception e)
            {
                Log.Error("Route in directory {0} is not a valid route: {1}", id, e.Message);
            }
        }
        return [.. ret];
    }

    public void ToggleArchive()
    {
        if (IsArchived)
        {
            string[] allArchivedFiles = Directory.GetFiles(RouteDirectory, "*.LSoff", SearchOption.TopDirectoryOnly);

            foreach (string file in allArchivedFiles)
            {
                try
                {
                    File.Move(file, file.Substring(0, file.Length - 6));
                }
                catch (IOException)
                { }
            }

            IsArchived = false;
        }
        else
        {
            Dictionary<string, ScenarioDb.ScenarioCompletion> filteredSDBCache = ScenarioDb.getScenarioDbRouteInfos(Id).Where(i =>
                i.Value == ScenarioDb.ScenarioCompletion.CompletedSuccessfully ||
                i.Value == ScenarioDb.ScenarioCompletion.CompletedFailed)
                .ToDictionary(i => i.Key, i => i.Value);
            Dictionary<string, ScenarioDb.ScenarioCompletion> mergedScenarioCompletionDb = filteredSDBCache
                .FullJoin(LocalScenarioDb, x => x.Key, x => x.Key, (filtered, local) =>
                {
                    if (filtered.Key is not null)
                        return new KeyValuePair<string, ScenarioDb.ScenarioCompletion>(filtered.Key, filtered.Value);
                    return new KeyValuePair<string, ScenarioDb.ScenarioCompletion>(local.Key, local.Value);
                })
                .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

            List<SerializableScenarioDb> entries = new List<SerializableScenarioDb>(mergedScenarioCompletionDb.Count);
            foreach (string key in mergedScenarioCompletionDb.Keys)
            {
                entries.Add(new SerializableScenarioDb(key, mergedScenarioCompletionDb[key]));
            }

            if (entries.Count != 0)
            {
                XmlSerializer serializer = new(typeof(List<SerializableScenarioDb>));

                FileStream fs = File.Open(Path.Combine(RouteDirectory, "LocoSwap_ScenarioDb.xml"), FileMode.Create);
                serializer.Serialize(fs, entries);
                fs.Close();
            }
            if (File.Exists(Path.Combine(RouteDirectory, "RouteProperties.xml")))
            {
                if (File.Exists(Path.Combine(RouteDirectory, "RouteProperties.xml.LSoff")))
                {
                    File.Delete(Path.Combine(RouteDirectory, "RouteProperties.xml.LSoff"));
                }
                File.Move(Path.Combine(RouteDirectory, "RouteProperties.xml"), Path.Combine(RouteDirectory, "RouteProperties.xml.LSoff"));
            }

            string[] apFiles = Directory.GetFiles(RouteDirectory, "*.ap", SearchOption.TopDirectoryOnly);
            foreach (string apPath in apFiles)
            {
                bool containsRouteProperties = false;
                try
                {
                    using ZipArchive zipFile = ZipFile.OpenRead(apPath);
                    ZipArchiveEntry? apEntry = zipFile.Entries.FirstOrDefault(entry => entry.FullName == "RouteProperties.xml");
                    containsRouteProperties = apEntry is not null;
                }
                catch (InvalidDataException e)
                {
                    Log.Error("Could not read .ap archive {0}: {1}", apPath, e.Message);
                    containsRouteProperties = false;
                }
                if (containsRouteProperties)
                {
                    if (File.Exists(apPath + ".LSoff"))
                    {
                        File.Delete(apPath + ".LSoff");
                    }
                    File.Move(apPath, apPath + ".LSoff");
                    break;
                }
            }
            IsArchived = true;
        }
    }
}

public class SerializableScenarioDb
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public SerializableScenarioDb()
    {
    }

    public SerializableScenarioDb(string key, ScenarioDb.ScenarioCompletion value)
    {
        Key = key;
        Value = value.ToString();
    }
}
