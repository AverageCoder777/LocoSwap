using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;
using LocoSwap.Properties;
using Serilog;

namespace LocoSwap;

    public enum ScenarioVehicleExistance
    {
        NotChecked,
        AllFound,
        Missing,
        MissingWithRules
    }

    public class Scenario : ModelBase
    {
        public enum Seasons
        {
            Spring,
            Summer,
            Autumn,
            Winter
        }

        private XDocument ScenarioProperties;
        private XDocument ScenarioXml;
        private readonly XNamespace Namespace = "http://www.kuju.com/TnT/2003/Delta";
        public string RouteId;
        private string _description;
        private ScenarioVehicleExistance _scenarioVehiclesExist = ScenarioVehicleExistance.NotChecked;

        public string Id { get; set; }
        public string Name { get; set; } = "Name not available";
        public string Description { get { return _description; } set { _description = value.Length == 0 ? null : value; } }
        public uint Duration { get; set; } = 0;
        public string Author { get; set; }
        public Seasons Season { get; set; }
        public string LocalizedSeason { get { return Language.Resources.ResourceManager.GetString("season_" + Season.ToString().ToLowerInvariant(), Language.Resources.Culture); } }
        public ScenarioDb.ScenarioCompletion Completion
        {
            get
            {
                ScenarioDb.ScenarioCompletion completionFromSDB = ScenarioDb.getScenarioDbInfos(RouteId, Id);
                if (completionFromSDB == ScenarioDb.ScenarioCompletion.CompletedSuccessfully || completionFromSDB == ScenarioDb.ScenarioCompletion.CompletedFailed)
                {
                    return completionFromSDB;
                }
                return CompletionFromLocalDb != ScenarioDb.ScenarioCompletion.Unknown ? CompletionFromLocalDb : completionFromSDB;
            }
        }
        public ScenarioDb.ScenarioCompletion CompletionFromLocalDb { get; set; } = ScenarioDb.ScenarioCompletion.Unknown;
        public string LocalizedCompletion
        {
            get
            {
                if (ScenarioDb.dbState == ScenarioDb.DBState.Loading)
                {
                    return Language.Resources.loading;
                }
                else
                {
                    return Language.Resources.ResourceManager.GetString("completion_" + Completion.ToString().ToLowerInvariant(), Language.Resources.Culture);
                }
            }
        }
        public bool IsArchived { get; set; } = false;
        public string[] VehiclesInvolvedInConsistOperation { get; set; }
        public string ApFileName { get; set; } = "";
        public string TooltipText { get => (ApFileName != "" ? Language.Resources.scenario_in_ap + Environment.NewLine : "") + Description; }

        public string ScenarioDirectory
        {
            get
            {
                return GetScenarioDirectory(RouteId, Id);
            }
        }
        public TimeSpan StartTime { get; set; }

        public string PlayerTrainName { get; set; } = "";

        public DateTime? LastPlayed { get; set; }

        public ScenarioVehicleExistance ScenarioVehiclesExist
        {
            get => _scenarioVehiclesExist;
            set => SetProperty(ref _scenarioVehiclesExist, value);
        }

        public Scenario()
        {
            RouteId = "";
            Id = "";
            Name = "";
        }

        public Scenario(Route route, string id, string apFileName)
        {
            ApFileName = apFileName;
            Load(route, id);

            if (Settings.Default.CheckScenarioConsists)
            {
                try
                {
                    ReadScenario();
                    GetConsists();
                }
                catch (Exception e)
                {
                    Log.Debug(e.ToString());
                }
            }
        }

        public void Load(Route route, string id)
        {
            RouteId = route.Id;
            Id = id;

            try
            {
                if (ApFileName != "")
                {
                    using ZipArchive apFile = ZipFile.OpenRead(ApFileName);
                    ZipArchiveEntry scenarioPropertiesFile = apFile.Entries.FirstOrDefault(file => file.FullName == "Scenarios/" + id + "/ScenarioProperties.xml");

                    using MemoryStream ms = new();
                    using (Stream entryStream = scenarioPropertiesFile.Open())
                    {
                        entryStream.CopyTo(ms);
                    }
                    ms.Position = 0;
                    ScenarioProperties = XDocument.Parse(new StreamReader(ms).ReadToEnd());
                }
                else
                {
                    string pathToLoad = "";

                    if (File.Exists(Path.Combine(ScenarioDirectory, "ScenarioProperties.xml")))
                    {
                        pathToLoad = Path.Combine(ScenarioDirectory, "ScenarioProperties.xml");
                    }
                    else
                    {
                        pathToLoad = Path.Combine(ScenarioDirectory, "ScenarioPropertiesLocoSwapOff.xml");
                        IsArchived = true;
                    }

                    ScenarioProperties = XmlDocumentLoader.Load(pathToLoad);
                }

                XElement displayName = ScenarioProperties.XPathSelectElement("/cScenarioProperties/DisplayName/Localisation-cUserLocalisedString");
                Name = Utilities.DetermineDisplayName(displayName);

                XElement descriptionNode = ScenarioProperties.XPathSelectElement("/cScenarioProperties/Description/Localisation-cUserLocalisedString");
                Description = Utilities.DetermineDisplayName(descriptionNode);

                Duration = uint.Parse(ScenarioProperties.XPathSelectElement("/cScenarioProperties/DurationMins").Value);

                Author = ScenarioProperties.XPathSelectElement("/cScenarioProperties/Author")?.Value;

                switch (ScenarioProperties.XPathSelectElement("/cScenarioProperties/Season").Value)
                {
                    case "SEASON_SPRING":
                        Season = Seasons.Spring;
                        break;
                    case "SEASON_SUMMER":
                        Season = Seasons.Summer;
                        break;
                    case "SEASON_AUTUMN":
                        Season = Seasons.Autumn;
                        break;
                    case "SEASON_WINTER":
                        Season = Seasons.Winter;
                        break;
                }

                StartTime = TimeSpan.FromSeconds(uint.Parse(ScenarioProperties.XPathSelectElement("/cScenarioProperties/StartTime").Value.Split('.')[0]));

                switch (ScenarioProperties.XPathSelectElement("/cScenarioProperties/ScenarioClass").Value)
                {
                    case "eFreeRoamScenarioClass":
                        PlayerTrainName = "Free roam";
                        break;
                    case "eTemplateScenarioClass":
                        PlayerTrainName = "Quick drive";
                        break;
                    default:
                        PlayerTrainName = Utilities.DetermineDisplayName(ScenarioProperties.XPathSelectElement("(/cScenarioProperties/FrontEndDriverList/sDriverFrontEndDetails/LocoName[../PlayerDriver = 1])[last()]/Localisation-cUserLocalisedString"));
                        break;
                }
            }
            catch (InvalidDataException e)
            {
                Log.Error("Error reading .ap archive {0}: {1}", ApFileName, e.Message);
                Name = Language.Resources.error_cannot_read_scenario;
                return;
            }
            catch (XmlException e)
            {
                Log.Error("Exception caught when trying to load ScenarioProperties.xml: {0}", e);

                Name = Language.Resources.error_cannot_read_scenario;
            }

            // Scenario infos extra-XML
            try
            {
                string potentialSavePath = Path.Combine(ScenarioDirectory, "CurrentSave.bin");
                if (File.Exists(potentialSavePath))
                {
                    LastPlayed = File.GetLastWriteTime(potentialSavePath);
                }

                CompletionFromLocalDb = route.LocalScenarioDb.ContainsKey(id) ? route.LocalScenarioDb[id] : ScenarioDb.ScenarioCompletion.NotInDB;
            }
            catch (Exception e)
            {
                Log.Warning("Exception caught when trying to get extra scenario info {0}", e);
            }
        }

        public static string GetScenarioDirectory(string routeId, string id)
        {
            return Path.Combine(GetScenariosDirectory(routeId), id);
        }
        public static string GetScenariosDirectory(string routeId)
        {
            return Path.Combine(Route.GetRouteDirectory(routeId), "Scenarios");
        }
        public void ReadScenario(IProgress<int> progress = null)
        {
            progress?.Report(10);

            string scenarioBinDir = "";

            if (ApFileName == "")
            {
                scenarioBinDir = ScenarioDirectory;
            }
            else
            {
                try
                {
                    using ZipArchive apFile = ZipFile.OpenRead(ApFileName);
                    ZipArchiveEntry binEntry = apFile.Entries.FirstOrDefault(entry => entry.FullName == "Scenarios/" + Id + "/Scenario.bin") ?? throw new Exception("Unable to load scenario: bin file not found within .ap file " + ApFileName + " and Id " + Id);
                    string extractPath = Path.Combine(Utilities.GetTempDir(), "Scenario.bin");
                    binEntry.ExtractToFile(extractPath, true);
                    scenarioBinDir = Utilities.GetTempDir();
                }
                catch (InvalidDataException e)
                {
                    Log.Error("Could not read .ap archive {0}: {1}", ApFileName, e.Message);
                    throw;
                }
            }

            ScenarioXml = TsSerializer.Load(Path.Combine(scenarioBinDir, "Scenario.bin"));

            progress?.Report(100);
        }

        public List<Consist> GetConsists(IProgress<int> progress = null)
        {
            progress?.Report(0);

            ScenarioVehiclesExist = ScenarioVehicleExistance.AllFound;

            VehiclesInvolvedInConsistOperation = ScenarioXml.XPathSelectElements("//cConsistOperations/DeltaTarget/cDriverInstructionTarget/RailVehicleNumber/e").Select(x => x.Value).ToArray();

            List<Consist> ret = new List<Consist>();
            IEnumerable<XElement> consists = ScenarioXml.Root.Descendants("cConsist");
            foreach (var consistRow in consists.Select((value, i) => (value, i)))
            {
                XElement consist = consistRow.value;
                int consistIdx = consistRow.i;
                Consist consistObj = new();

                XElement driver = consist.Element("Driver").Element("cDriver");
                string name = "Loose Consist";
                if (driver is not null)
                {
                    IEnumerable<XElement> names = driver.Element("ServiceName").Element("Localisation-cUserLocalisedString").Elements();
                    foreach (XElement nameElement in names)
                    {
                        if (nameElement.Name == "Key" || nameElement.Name == "Other" || nameElement.Value == "") continue;
                        name = nameElement.Value;
                        break;
                    }
                    XElement playerDriver = driver.Element("PlayerDriver");
                    if (playerDriver.Value == "1")
                    {
                        consistObj.IsPlayerConsist = true;
                    }
                }

                IEnumerable<XElement> vehicles = consist.Element("RailVehicles").Descendants("cOwnedEntity");
                foreach (var vehicleRow in vehicles.Select((value, i) => (value, i)))
                {
                    int vehicleIdx = vehicleRow.i;
                    XElement vehicle = vehicleRow.value;
                    XElement blueprintID = vehicle.Element("BlueprintID").Element("iBlueprintLibrary-cAbsoluteBlueprintID");
                    string provider = blueprintID.Element("BlueprintSetID").Element("iBlueprintLibrary-cBlueprintSetID").Element("Provider").Value;
                    string product = blueprintID.Element("BlueprintSetID").Element("iBlueprintLibrary-cBlueprintSetID").Element("Product").Value;
                    string path = blueprintID.Element("BlueprintID").Value;
                    string vehicleName = vehicle.Element("Name").Value;
                    VehicleType type;
                    if (vehicle.Descendants("cEngine").Any())
                        type = VehicleType.Engine;
                    else
                        type = VehicleType.Wagon;
                    string number = "";
                    XElement uniqueNumber = vehicle.Descendants("UniqueNumber").FirstOrDefault();
                    if (uniqueNumber is not null)
                    {
                        number = uniqueNumber.Value;
                    }
                    bool flipped = false;
                    XElement flippedElement = vehicle.Descendants("Flipped").FirstOrDefault();
                    if (flippedElement is not null)
                    {
                        flipped = flippedElement.Value == "1";
                    }
                    IEnumerable<XElement> positions = vehicle.Descendants("Position");
                    float length = Math.Abs(float.Parse(positions.ElementAt(0).Value, CultureInfo.InvariantCulture) - float.Parse(positions.ElementAt(1).Value, CultureInfo.InvariantCulture));

                    ScenarioVehicle v = new ScenarioVehicle(vehicleIdx, provider, product, path, vehicleName, number, flipped, length, VehiclesInvolvedInConsistOperation.Contains(number))
                    {
                        Type = type
                    };

                    XElement reskinBlueprintIdElement = vehicle.Element("ReskinBlueprintID");
                    try
                    {
                        var reskinProvider = reskinBlueprintIdElement.Descendants("Provider").First().Value;
                        if (reskinProvider != "")
                        {
                            var reskinProduct = reskinBlueprintIdElement.Descendants("Product").First().Value;
                            var reskinBlueprintId = reskinBlueprintIdElement.Descendants("BlueprintID").First().Value;
                            v.IsReskin = true;
                            v.ReskinProvider = reskinProvider;
                            v.ReskinProduct = reskinProduct;
                            v.ReskinBlueprintId = reskinBlueprintId;
                            Log.Debug("{0} is a reskin at {1}\\{2}\\{3}", v.Name, reskinProvider, reskinProduct, reskinBlueprintId);
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Debug("Exception caught when determining whether a ScenarioVehicle is reskin\n{0}", e);
                    }

                    consistObj.Vehicles.Add(v);
                }
                consistObj.Idx = consistIdx;
                consistObj.Name = name;
                ret.Add(consistObj);
            }

            foreach (var row in ret.Select((value, i) => (value, i)))
            {
                Consist consist = row.value;

                foreach (var vehicle in consist.Vehicles)
                {
                    VehicleAvailibilityResult abilility = VehicleAvailibility.IsVehicleAvailable(vehicle);
                    if (abilility.Available)
                    {
                        if (vehicle.DisplayName != "") continue;
                        vehicle.DisplayName = VehicleAvailibility.GetVehicleDisplayName(vehicle);
                        continue;
                    }

                    SwapPresetItem foundSubst = Settings.Default.Preset.Find(vehicle.XmlPath);
                    if (foundSubst != default)
                    {
                        vehicle.Exists = VehicleExistance.MissingWithRule;
                        vehicle.PossibleSubstitutionDisplayName = Language.Resources.rule + " : " + foundSubst.NewName + (foundSubst.NewLength != 0 ? " - " + foundSubst.NewLength + "m" : "");
                        if (ScenarioVehiclesExist != ScenarioVehicleExistance.Missing)
                        {
                            ScenarioVehiclesExist = ScenarioVehicleExistance.MissingWithRules;
                        }
                    }
                    else
                    {
                        vehicle.Exists = VehicleExistance.Missing;
                        ScenarioVehiclesExist = ScenarioVehicleExistance.Missing;
                    }

                    consist.IsComplete = (consist.IsComplete != ConsistVehicleExistance.Missing && foundSubst != default) ?
                        ConsistVehicleExistance.MissingWithRules :
                        ConsistVehicleExistance.Missing;
                }
                progress?.Report((int)Math.Ceiling((float)row.i / ret.Count * 100));
            }

            return ret;
        }

        private void CreateBlueprintSetPreLoad(string provider, string product)
        {
            XElement rBlueprintSetPreLoad = ScenarioProperties.Root.Element("RBlueprintSetPreLoad");
            IEnumerable<XElement> entriesFound = from item in rBlueprintSetPreLoad.Elements("iBlueprintLibrary-cBlueprintSetID")
                                                 where item.Element("Provider").Value.ToString() == provider &&
                                                       item.Element("Product").Value.ToString() == product
                                                 select item;
            if (entriesFound.FirstOrDefault() is not null) return;

            XElement entry = new XElement("iBlueprintLibrary-cBlueprintSetID");
            Random idRandom = Random.Shared;

            int id;
            do
            {
                id = idRandom.Next(100000000, 999999999);
            } while (ScenarioProperties.Descendants().Any(elem => elem.Attribute(Namespace + "id") is not null && elem.Attribute(Namespace + "id").Value == id.ToString()));

            entry.SetAttributeValue(Namespace + "id", id.ToString());
            XElement providerElement = new("Provider");
            providerElement.SetAttributeValue(Namespace + "type", "cDeltaString");
            providerElement.SetValue(provider);
            XElement productElement = new("Product");
            productElement.SetAttributeValue(Namespace + "type", "cDeltaString");
            productElement.SetValue(product);
            entry.Add(providerElement, productElement);

            rBlueprintSetPreLoad.Add(entry);

            return;
        }

        public void ReplaceVehicle(int consistIdx, int vehicleIdx, AvailableVehicle newVehicle)
        {
            XElement consist = ScenarioXml.Root.Descendants("cConsist").Skip(consistIdx).FirstOrDefault() ?? throw new Exception("Consist not found");
            XElement vehicle = consist.Element("RailVehicles").Descendants("cOwnedEntity").Skip(vehicleIdx).FirstOrDefault() ?? throw new Exception("Vehicle not found");
            XElement blueprintID = vehicle.Element("BlueprintID").Element("iBlueprintLibrary-cAbsoluteBlueprintID");
            var origBlueprintID = blueprintID.Element("BlueprintID").Value;
            blueprintID.Element("BlueprintSetID").Element("iBlueprintLibrary-cBlueprintSetID").Element("Provider").SetValue(newVehicle.Provider);
            blueprintID.Element("BlueprintSetID").Element("iBlueprintLibrary-cBlueprintSetID").Element("Product").SetValue(newVehicle.Product);
            blueprintID.Element("BlueprintID").SetValue(newVehicle.BlueprintId);
            vehicle.Element("Name").SetValue(newVehicle.Name);

            XElement reskinBlueprintID = vehicle.Element("ReskinBlueprintID").Element("iBlueprintLibrary-cAbsoluteBlueprintID");
            if (newVehicle.IsReskin)
            {
                Log.Debug("ReplaceVehicle: Reskin set to {0}", newVehicle.ReskinXmlPath);
                reskinBlueprintID.Element("BlueprintSetID").Element("iBlueprintLibrary-cBlueprintSetID").Element("Provider").SetValue(newVehicle.ReskinProvider);
                reskinBlueprintID.Element("BlueprintSetID").Element("iBlueprintLibrary-cBlueprintSetID").Element("Product").SetValue(newVehicle.ReskinProduct);
                reskinBlueprintID.Element("BlueprintID").SetValue(newVehicle.ReskinBlueprintId);
            }
            else
            {
                Log.Debug("ReplaceVehicle: Remove reskin info");
                reskinBlueprintID.Element("BlueprintSetID").Element("iBlueprintLibrary-cBlueprintSetID").Element("Provider").SetValue("");
                reskinBlueprintID.Element("BlueprintSetID").Element("iBlueprintLibrary-cBlueprintSetID").Element("Product").SetValue("");
                reskinBlueprintID.Element("BlueprintID").SetValue("");
            }

            XElement cElement = vehicle.Descendants().FirstOrDefault(element => element.Name == "cWagon" || element.Name == "cEngine" || element.Name == "cTender") ?? throw new Exception("Cannot find cWagon or cEngine element!");
            if (cElement.Name == "cEngine" && newVehicle.Type != VehicleType.Engine)
            {
                cElement.Elements()
                    .Where(element => element.Name == "DisabledEngine" || element.Name == "AWSTimer" || element.Name == "AWSExpired" || element.Name == "TPWSDistance")
                    .Remove();

                vehicle.Element("Component").Element("cEngineSimContainer").Remove();
            }
            if (cElement.Name == "cTender" && newVehicle.Type != VehicleType.Tender)
            {
                cElement.Elements()
                    .Where(element => element.Name == "CoalLevel" || element.Name == "WaterLevel")
                    .Remove();
            }

            if (newVehicle.Type == VehicleType.Wagon)
            {
                cElement.Name = "cWagon";
            }
            else if (newVehicle.Type == VehicleType.Engine && cElement.Name != "cEngine")
            {
                cElement.Name = "cEngine";
                Log.Debug("Creating additional nodes for replacement {0}", newVehicle.DisplayName);
                XElement disabledEngine = new XElement("DisabledEngine");
                disabledEngine.SetAttributeValue(Namespace + "type", "bool");
                disabledEngine.SetValue("0");

                XElement awsTimer = new("AWSTimer");
                awsTimer.SetAttributeValue(Namespace + "type", "sFloat32");
                awsTimer.SetAttributeValue(Namespace + "alt_encoding", "0000000000000000");
                awsTimer.SetAttributeValue(Namespace + "precision", "string");
                awsTimer.SetValue("0");

                XElement awsExpired = new("AWSExpired");
                awsExpired.SetAttributeValue(Namespace + "type", "bool");
                awsExpired.SetValue("0");

                XElement tpwsDistance = new("TPWSDistance");
                tpwsDistance.SetAttributeValue(Namespace + "type", "sFloat32");
                tpwsDistance.SetAttributeValue(Namespace + "alt_encoding", "0000000000000000");
                tpwsDistance.SetAttributeValue(Namespace + "precision", "string");
                tpwsDistance.SetValue("0");

                cElement.Add(disabledEngine, awsTimer, awsExpired, tpwsDistance);

                Random idRandom = Random.Shared;

                int id;
                do
                {
                    id = idRandom.Next(100000000, 999999999);
                } while (ScenarioXml.Descendants().Any(elem => elem.Attribute(Namespace + "id") is not null && elem.Attribute(Namespace + "id").Value == id.ToString()));
                XElement cEngineSimContainer = new XElement("cEngineSimContainer");
                cEngineSimContainer.SetAttributeValue(Namespace + "id", id.ToString());
                vehicle.Element("Component").Add(cEngineSimContainer);
            }
            else if (newVehicle.Type == VehicleType.Tender && cElement.Name != "cTender")
            {
                cElement.Name = "cTender";
                Log.Debug("Creating additional tender nodes for replacement {0}", newVehicle.DisplayName);

                XElement coalLevel = new("CoalLevel");
                coalLevel.SetAttributeValue(Namespace + "type", "sFloat32");
                coalLevel.SetAttributeValue(Namespace + "alt_encoding", "0000000000000000");
                coalLevel.SetAttributeValue(Namespace + "precision", "string");
                coalLevel.SetValue("0");

                XElement waterLevel = new XElement("WaterLevel");
                waterLevel.SetAttributeValue(Namespace + "type", "sFloat32");
                waterLevel.SetAttributeValue(Namespace + "alt_encoding", "0000000000000000");
                waterLevel.SetAttributeValue(Namespace + "precision", "string");
                waterLevel.SetValue("0");

                cElement.Add(coalLevel, waterLevel);
            }

            XElement cCargoComponent = vehicle.Element("Component").Element("cCargoComponent")?.Element("InitialLevel");
            if (cCargoComponent is not null)
            {
                int cargoCount = cCargoComponent.Elements().Count();
                if (newVehicle.CargoCount > cargoCount)
                {
                    Log.Debug("Need to create cargo initial level holders {0} -> {1}", cargoCount, newVehicle.CargoCount);
                    for (int i = cargoCount; i < newVehicle.CargoCount; ++i)
                    {
                        var newNode = Utilities.GenerateCargoComponentItem(
                            newVehicle.CargoComponents[i].Capacity,
                            newVehicle.CargoComponents[i].AltEncoding);
                        cCargoComponent.Add(newNode);
                    }
                }
                else if (newVehicle.CargoCount < cargoCount)
                {
                    Log.Debug("Need to remove cargo initial level holders {0} -> {1}", cargoCount, newVehicle.CargoCount);
                    cCargoComponent.Elements().Take(cargoCount - newVehicle.CargoCount).Remove();
                }
            }
            XElement cEntityContainer = vehicle.Element("Component").Element("cEntityContainer").Element("StaticChildrenMatrix");
            int entityCount = cEntityContainer.Elements().Count();
            if (newVehicle.EntityCount > entityCount)
            {
                Log.Debug("Need to add entities {0} -> {1}", entityCount, newVehicle.EntityCount);
                for (int i = entityCount; i < newVehicle.EntityCount; ++i)
                {
                    var newNode = Utilities.GenerateEntityContainerItem();
                    cEntityContainer.Add(newNode);
                }
            }
            else if (newVehicle.EntityCount < entityCount)
            {
                Log.Debug("Need to remove entities {0} -> {1}", entityCount, newVehicle.EntityCount);
                cEntityContainer.Elements().Take(entityCount - newVehicle.EntityCount).Remove();
            }
            if (consist.Element("Driver").Element("cDriver") is not null)
            {
                XElement cDriver = consist.Element("Driver").Element("cDriver");
                if (cDriver.Element("PlayerDriver") is not null)
                {
                    if (cDriver.Element("PlayerDriver").Value == "1")
                    {
                        Log.Debug("Train is driven by player; checking whether the loco is swapped");
                        var key = cDriver.Element("ServiceName").Descendants("Key").First().Value;
                        XElement sDriverFrontEndDetails = ScenarioProperties.Root.Element("FrontEndDriverList")
                            .Elements("sDriverFrontEndDetails").FirstOrDefault(element => element.Element("ServiceName").Element("Localisation-cUserLocalisedString").Element("Key").Value == key);
                        if (sDriverFrontEndDetails is null)
                        {
                            Log.Debug("Could not find sDriverFrontEndDetails with key {0}!", key);
                        }
                        else
                        {
                            var consistLocoBlueprintId = sDriverFrontEndDetails.Element("LocoBP").Descendants("BlueprintID").First().Value;
                            if (consistLocoBlueprintId == origBlueprintID)
                            {
                                Log.Debug("Update new sDriverFrontEndDetails to Blueprint ID {0}", newVehicle.BlueprintId);
                                XElement destLocalisedString = sDriverFrontEndDetails.Element("LocoName").Element("Localisation-cUserLocalisedString");
                                XElement origLocalisedString = newVehicle.NameLocalisedString;
                                Utilities.CopyUserLocalisedString(destLocalisedString, origLocalisedString);
                                sDriverFrontEndDetails.Element("LocoBP").Descendants("Provider").First().Value = newVehicle.Provider;
                                sDriverFrontEndDetails.Element("LocoBP").Descendants("Product").First().Value = newVehicle.Product;
                                sDriverFrontEndDetails.Element("LocoBP").Descendants("BlueprintID").First().Value = newVehicle.BlueprintId;
                                sDriverFrontEndDetails.Element("LocoAuthor").Value = newVehicle.Provider;
                                string newVehicleXmlPath = newVehicle.XmlPath;
                                sDriverFrontEndDetails.Element("FilePath").Value = newVehicleXmlPath.Substring(0, newVehicleXmlPath.LastIndexOf('\\'));
                            }
                        }
                    }
                }
            }

            CreateBlueprintSetPreLoad(newVehicle.Provider, newVehicle.Product);
            if (newVehicle.IsReskin)
            {
                CreateBlueprintSetPreLoad(newVehicle.ReskinProvider, newVehicle.ReskinProduct);
            }
        }

        public void ChangeVehicleNumber(int consistIdx, int vehicleIdx, string newNumber)
        {
            XElement consist = ScenarioXml.Root.Descendants("cConsist").Skip(consistIdx).FirstOrDefault() ?? throw new Exception("Consist not found");
            XElement vehicle = consist.Element("RailVehicles").Descendants("cOwnedEntity").Skip(vehicleIdx).FirstOrDefault() ?? throw new Exception("Vehicle not found");
            XElement uniqueNumber = vehicle.Descendants("UniqueNumber").FirstOrDefault();

            string originalNumber = uniqueNumber.Value;
            Log.Debug("Changing vehicle number {0} to {1}", originalNumber, newNumber);

            var cDriver = consist.Element("Driver").Element("cDriver");
            if (cDriver is not null)
            {
                var initialRV = cDriver.Element("InitialRV");
                var row = initialRV.Elements("e").Skip(vehicleIdx).FirstOrDefault();
                if (row is not null)
                {
                    if (row.Value == originalNumber)
                    {
                        Log.Debug("InitialRV number matched, going to update");
                        row.Value = newNumber;
                    }
                    else
                    {
                        Log.Debug("InitialRV number did not match, vehicle is {0}, initialRV is {1}, skipping update.", originalNumber, row.Value);
                    }
                }
            }

            var cConsistOperations = ScenarioXml.Root.Descendants("cConsistOperations");
            var operationTargetNumbers = from item in cConsistOperations.Elements("DeltaTarget").Elements("cDriverInstructionTarget").Elements("RailVehicleNumber").Elements("e")
                                         where item.Value == originalNumber
                                         select item;
            Log.Debug("{0} matching instructions found", operationTargetNumbers.Count());
            foreach (XElement e in operationTargetNumbers)
            {
                e.Value = newNumber;
            }

            uniqueNumber.SetValue(newNumber);
        }

        public void ChangeVehicleFlipped(int consistIdx, int vehicleIdx, bool flipped)
        {
            XElement consist = ScenarioXml.Root.Descendants("cConsist").Skip(consistIdx).FirstOrDefault() ?? throw new Exception("Consist not found");
            XElement vehicle = consist.Element("RailVehicles").Descendants("cOwnedEntity").Skip(vehicleIdx).FirstOrDefault() ?? throw new Exception("Vehicle not found");
            XElement flippedElement = vehicle.Descendants("Flipped").FirstOrDefault();
            if (flippedElement is null)
            {
                Log.Debug("Consist {0}, Vehicle {1} does not have Flipped property!", consistIdx, vehicleIdx);
                return;
            }
            flippedElement.Value = flipped ? "1" : "0";
            return;
        }

        public ScenarioVehicle InsertVehicle(int consistIdx, int insertPos, AvailableVehicle vehicle)
        {
            XElement consist = ScenarioXml.Root.Descendants("cConsist").Skip(consistIdx).FirstOrDefault() ?? throw new Exception("Consist not found");
            XElement vehicles = consist.Element("RailVehicles");

            bool atEnd = insertPos >= vehicles.Elements("cOwnedEntity").Count();

            var insert = VehicleGenerator.GenerateVehicle(
                atEnd ? vehicles.Elements("cOwnedEntity").Last() : vehicles.Elements("cOwnedEntity").ElementAt(insertPos),
                vehicle);
            var elem = insert.Item1;
            elem.Attribute(XNamespace.Xmlns + "d").Remove();

            if (atEnd)
            {
                vehicles.Add(elem);
            }
            else
            {
                vehicles.Elements("cOwnedEntity").ElementAt(insertPos).AddBeforeSelf(elem);
            }

            var cDriver = consist.Element("Driver").Element("cDriver");
            if (cDriver is not null)
            {
                var e = new XElement("e");
                e.SetAttributeValue(Namespace + "type", "cDeltaString");
                e.SetValue(insert.Item2.Number);

                var initialRV = cDriver.Element("InitialRV");
                if (atEnd)
                {
                    initialRV.Add(e);
                }
                else
                {
                    var row = initialRV.Elements("e").ElementAt(insertPos);
                    row?.AddBeforeSelf(e);
                }
            }

            CreateBlueprintSetPreLoad(vehicle.Provider, vehicle.Product);

            return insert.Item2;
        }

        public void RemoveVehicle(int consistIdx, int vehicleIdx)
        {
            XElement consist = ScenarioXml.Root.Descendants("cConsist").Skip(consistIdx).FirstOrDefault() ?? throw new Exception("Consist not found");
            XElement vehicles = consist.Element("RailVehicles");
            if (vehicles.Elements("cOwnedEntity").Count() <= vehicleIdx)
            {
                throw new Exception("Vehicle index out of range");
            }
            var elem = vehicles.Elements("cOwnedEntity").ElementAt(vehicleIdx);
            var uniqueNumber = elem.Descendants("UniqueNumber").FirstOrDefault();

            string originalNumber = uniqueNumber.Value;
            var cDriver = consist.Element("Driver").Element("cDriver");
            if (cDriver is not null)
            {
                var initialRV = cDriver.Element("InitialRV");
                var row = initialRV.Elements("e").Skip(vehicleIdx).FirstOrDefault();
                if (row is not null)
                {
                    if (row.Value == originalNumber)
                    {
                        Log.Debug("InitialRV number matched, going to remove");
                        row.Remove();
                    }
                    else
                    {
                        Log.Debug("InitialRV number did not match, vehicle is {0}, initialRV is {1}, skipping removal.", originalNumber, row.Value);
                    }
                }
            }

            var cConsistOperations = ScenarioXml.Root.Descendants("cConsistOperations");
            var operationTargetNumbers = from item in cConsistOperations.Elements("DeltaTarget").Elements("cDriverInstructionTarget").Elements("RailVehicleNumber").Elements("e")
                                         where item.Value == originalNumber
                                         select item;
            Log.Debug("{0} matching instructions found", operationTargetNumbers.Count());
            foreach (XElement e in operationTargetNumbers)
            {
                e.Remove();
            }

            elem.Remove();

            return;
        }

        public void Save()
        {
            if (ApFileName != "")
            {
                try
                {
                    using ZipArchive apFile = ZipFile.OpenRead(ApFileName);
                    string destDir = Route.GetRouteDirectory(RouteId);
                    string prefix = "Scenarios/" + Id + "/";
                    string targetDir = Path.GetFullPath(Path.Combine(destDir, "Scenarios", Id));
                    foreach (ZipArchiveEntry entry in apFile.Entries)
                    {
                        if (entry.FullName.StartsWith(prefix) && !string.IsNullOrEmpty(entry.Name))
                        {
                            string relativePath = entry.FullName.Substring(prefix.Length).Replace('/', Path.DirectorySeparatorChar);
                            string destPath = Path.GetFullPath(Path.Combine(targetDir, relativePath));
                            if (!destPath.StartsWith(targetDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                            {
                                throw new Exception("Unsafe path in archive entry: " + entry.FullName);
                            }
                            Directory.CreateDirectory(Path.GetDirectoryName(destPath));
                            entry.ExtractToFile(destPath, true);
                        }
                    }
                }
                catch (Exception)
                {
                    throw new Exception("Unable to save scenario: something went wrong while trying to extract the scenario from its .ap file");
                }
                ApFileName = "";
            }

            string propertiesXmlPath = Path.Combine(Utilities.GetTempDir(), "ScenarioProperties.xml");
            XmlWriterSettings xmlWriterSettings = new XmlWriterSettings
            {
                Indent = true,
                IndentChars = "\t",
                Encoding = new UTF8Encoding(false),
                NewLineHandling = NewLineHandling.None
            };

            using FileStream stream = new(propertiesXmlPath, FileMode.Create);
            if (Settings.Default.ScenarioNameSuffix != "")
            {
                IEnumerable<XElement> displayNameLanguageNodes = ScenarioProperties.XPathSelectElements("/cScenarioProperties/DisplayName/Localisation-cUserLocalisedString/*");
                foreach (XElement displayNameLanguageNode in displayNameLanguageNodes)
                {
                    if (displayNameLanguageNode.Name != "Key" && displayNameLanguageNode.Value != "" && !displayNameLanguageNode.Value.EndsWith(Settings.Default.ScenarioNameSuffix))
                    {
                        displayNameLanguageNode.SetValue(displayNameLanguageNode.Value + " " + Settings.Default.ScenarioNameSuffix);
                    }
                }
            }

            using (XmlWriter writer = XmlWriter.Create(stream, xmlWriterSettings))
            {
                ScenarioProperties.Save(writer);
            }
            stream.Flush();

            TsSerializer.Save(ScenarioXml, Path.Combine(Utilities.GetTempDir(), "Scenario.bin"));

            var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var scenarioFileName = Path.Combine(ScenarioDirectory, "Scenario.bin");
            var scenarioBackupFileName = Path.Combine(ScenarioDirectory, $"ScenarioBackup-{timestamp}.bin");
            var scenarioPropertiesFileName = Path.Combine(ScenarioDirectory, "ScenarioProperties.xml");
            var scenarioPropertiesBackupFileName = Path.Combine(ScenarioDirectory, $"ScenarioPropertiesBackup-{timestamp}.xml");

            File.Copy(scenarioFileName, scenarioBackupFileName);
            File.Copy(scenarioPropertiesFileName, scenarioPropertiesBackupFileName);

            File.Copy(Path.Combine(Utilities.GetTempDir(), "Scenario.bin"), scenarioFileName, true);
            File.Copy(propertiesXmlPath, scenarioPropertiesFileName, true);
        }

        public void Delete()
        {
            if (ApFileName == "")
            {
                Directory.Delete(ScenarioDirectory, true);
            }
        }
    }
