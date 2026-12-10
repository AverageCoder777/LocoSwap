using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using Serilog;

namespace LocoSwap;

public class AvailableVehicle : Vehicle
{
    private static readonly XNamespace Namespace = "http://www.kuju.com/TnT/2003/Delta";
    private static readonly ConcurrentDictionary<string, VehicleBinMetadata> _metadataCache = new(StringComparer.OrdinalIgnoreCase);

    private List<(string Capacity, string AltEncoding)> _cargoComponents = [];
    private int _entityCount;
    private List<string> _numberingList = [];
    private XElement _nameLocalisedString = new("Localisation-cUserLocalisedString");
    internal List<(string Capacity, string AltEncoding)> CargoComponents
    {
        get => _cargoComponents;
        set => SetProperty(ref _cargoComponents, value);
    }
    public int CargoCount
    {
        get => _cargoComponents?.Count ?? 0;
    }
    public int EntityCount
    {
        get => _entityCount;
        set => SetProperty(ref _entityCount, value);
    }
    internal List<string> NumberingList
    {
        get => _numberingList;
        set => SetProperty(ref _numberingList, value);
    }
    public XElement NameLocalisedString
    {
        get => _nameLocalisedString;
        set => SetProperty(ref _nameLocalisedString, value);
    }

    public AvailableVehicle() { }

    public AvailableVehicle(string binPath, bool acceptReskin = true)
    {
        ArgumentNullException.ThrowIfNull(binPath);
        InitializeAsync(binPath, acceptReskin, CancellationToken.None).GetAwaiter().GetResult();
    }

    public static Task<AvailableVehicle> CreateAsync(string binPath, bool acceptReskin = true, byte[]? data = null, CancellationToken cancellationToken = default)
    {
        return Task.Run(async () =>
        {
            var vehicle = new AvailableVehicle();
            await vehicle.InitializeAsync(binPath, acceptReskin, cancellationToken, data).ConfigureAwait(false);
            return vehicle;
        }, cancellationToken);
    }

    private async Task InitializeAsync(string binPath, bool acceptReskin, CancellationToken cancellationToken, byte[]? data = null)
    {
        string[] binPathComponents = binPath.Split('\\');
        Provider = binPathComponents[0];
        Product = binPathComponents[1];
        BlueprintId = Path.ChangeExtension(string.Join("\\", binPathComponents.Skip(2)), "xml");
        Exists = VehicleExistance.Found;

        _metadataCache.TryGetValue(binPath, out VehicleBinMetadata? metadata);

        string actualBinPath = Path.Combine(Properties.Settings.Default.TsPath, "Assets", binPath);
        byte[]? actualData = data;

        if (metadata is null)
        {
            if (data is null)
            {
                VehicleAvailibilityResult selfAvalibility = VehicleAvailibility.IsVehicleAvailable(this);
                if (!selfAvalibility.Available)
                {
                    throw new FileNotFoundException("Unable to load vehicle: bin file not found");
                }

                if (selfAvalibility.InApFile)
                {
                    try
                    {
                        await using var zipFile = await ZipFile.OpenReadAsync(selfAvalibility.ApPath!, cancellationToken);
                        var binEntry = zipFile.Entries.FirstOrDefault(entry => entry.FullName == selfAvalibility.PathWithinAp) ?? throw new FileNotFoundException("Unable to load vehicle: bin file not found within .ap file");
                        var baseName = Path.GetFileNameWithoutExtension(selfAvalibility.PathWithinAp);
                        var tempName = $"{baseName}-{Random.Shared.Next(10000, 99999)}.bin";
                        actualBinPath = Path.Combine(Utilities.GetTempDir(), tempName);
                        Utilities.RemoveFile(actualBinPath);

                        await using var fileStream = new FileStream(actualBinPath, FileMode.Create);
                        await using var entryStream = await binEntry.OpenAsync(cancellationToken);
                        await entryStream.CopyToAsync(fileStream, cancellationToken);
                        await fileStream.FlushAsync(cancellationToken);
                        Log.Debug("Extract to {0}", actualBinPath);
                    }
                    catch (InvalidDataException e)
                    {
                        Log.Error("Could not read .ap archive {0}: {1}", selfAvalibility.ApPath, e.Message);
                        throw new InvalidDataException("Unable to load vehicle: corrupted .ap archive", e);
                    }
                }
            }
        }

        bool nativeUsed = false;
        if (metadata is null && NativeSerz.UseNativeSerz)
        {
            try
            {
                NativeSerz.NativeParseResult parseResult = actualData is not null
                    ? NativeSerz.ParseVehicleBytes(actualData, Properties.Settings.Default.Language)
                    : NativeSerz.ParseVehicleBin(actualBinPath, Properties.Settings.Default.Language);
                if (parseResult is NativeSerz.NativeParseSuccess parseSuccess && parseSuccess.Metadata is not null)
                {
                    metadata = parseSuccess.Metadata;
                    _metadataCache[binPath] = metadata;
                }
                else if (parseResult is NativeSerz.NativeParseFailure parseFailure)
                {
                    Log.Debug("Native serz failed: {0}", parseFailure.Error);
                    metadata = null;
                }
            }
            catch (Exception e)
            {
                Log.Debug("Native serz exception: {0}", e.Message);
                metadata = null;
            }
        }

        if (metadata is not null)
        {
            try
            {
                Name = metadata.Name;
                DisplayName = string.IsNullOrEmpty(metadata.PreferredDisplayName) ? metadata.Name : metadata.PreferredDisplayName;

                Length = metadata.Length;

                if (metadata.BlueprintKind is "Engine")
                    Type = VehicleType.Engine;
                else if (metadata.BlueprintKind is "Wagon")
                    Type = VehicleType.Wagon;
                else if (metadata.BlueprintKind is "Tender")
                    Type = VehicleType.Tender;
                else if (metadata.BlueprintKind is "Reskin")
                {
                    if (!acceptReskin)
                    {
                        throw new InvalidDataException("Reskin found but not accepted!");
                    }
                    Log.Debug("{name} is a reskin! Trying to fill out rest of the info from the vehicle itself.", DisplayName);
                    IsReskin = true;
                    ReskinProvider = Provider;
                    ReskinProduct = Product;
                    ReskinBlueprintId = BlueprintId;

                    if (metadata.Reskin is null)
                    {
                        throw new InvalidDataException("Cannot get vehicle information from reskin blueprint.");
                    }
                    Provider = metadata.Reskin.Provider;
                    Product = metadata.Reskin.Product;
                    BlueprintId = metadata.Reskin.BlueprintId;

                    _nameLocalisedString = RebuildLocalisedString(metadata.DisplayName);

                    string mainVehicleBinPath = Path.ChangeExtension(XmlPath, "bin");
                    AvailableVehicle mainVehicle = await CreateAsync(mainVehicleBinPath, false, cancellationToken: cancellationToken).ConfigureAwait(false);
                    Type = mainVehicle.Type;
                    EntityCount = mainVehicle.EntityCount;
                    CargoComponents = mainVehicle.CargoComponents;
                    NumberingList = mainVehicle.NumberingList;

                    Log.Debug("After loading main vehicle: Type={0}, EntityCount={1}, CargoCount={2}", Type, EntityCount, CargoCount);
                    nativeUsed = true;
                    return;
                }
                else
                {
                    throw new InvalidDataException("The blueprint is not an engine, wagen or reskin");
                }

                EntityCount = metadata.EntityCount;

                CargoComponents = [];
                foreach (var c in metadata.Cargo)
                {
                    CargoComponents.Add((c.Capacity, c.AltEncoding));
                }

                try
                {
                    if (!string.IsNullOrEmpty(metadata.NumberingListPath))
                    {
                        NumberingList = VehicleAvailibility.GetNumberingList(metadata.NumberingListPath);
                    }
                    else
                    {
                        NumberingList = [];
                    }
                }
                catch (Exception)
                {
                    NumberingList = [];
                }

                _nameLocalisedString = RebuildLocalisedString(metadata.DisplayName);
                nativeUsed = true;
            }
            catch (Exception e)
            {
                Log.Debug("Native serz exception: {0}", e.Message);
                nativeUsed = false;
                metadata = null;
            }
        }

        if (!nativeUsed)
        {
            if (!File.Exists(actualBinPath) && actualData is not null)
            {
                var tempName = Path.GetFileName(binPath);
                actualBinPath = Path.Combine(Utilities.GetTempDir(), tempName);
                Utilities.RemoveFile(actualBinPath);
                await File.WriteAllBytesAsync(actualBinPath, actualData, cancellationToken);
            }
            XDocument document;
            try
            {
                document = await TsSerializer.LoadAsync(actualBinPath, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                Log.Debug("Failed to load vehicle blueprint: {0}", e);
                throw new InvalidDataException("Failed to load vehicle blueprint");
            }
            IEnumerable<XElement> blueprints = from item in document.Root!.Descendants()
                                               where item.Name == "cEngineBlueprint" || item.Name == "cWagonBlueprint" || item.Name == "cReskinBlueprint" || item.Name == "cTenderBlueprint"
                                               select item;
            XElement blueprint = blueprints.FirstOrDefault() ?? throw new InvalidDataException("The blueprint is not an engine, wagen or reskin");
            Name = blueprint.Element("Name")!.Value;

            DisplayName = Name;
            XElement displayNameNode = document.Root.Descendants("DisplayName").Elements("Localisation-cUserLocalisedString").First();
            _nameLocalisedString = document.Root.Descendants("DisplayName").Elements("Localisation-cUserLocalisedString").First();
            var preferredDisplayName = Utilities.DetermineDisplayName(displayNameNode);
            if (!string.IsNullOrEmpty(preferredDisplayName)) DisplayName = preferredDisplayName;

            var collisionLengthNode = document.Root.Descendants("CollisionLength").FirstOrDefault(); if (collisionLengthNode is not null) Length = float.Parse(collisionLengthNode.Value, CultureInfo.InvariantCulture);

            if (blueprint.Name == "cEngineBlueprint")
                Type = VehicleType.Engine;
            else if (blueprint.Name == "cWagonBlueprint")
                Type = VehicleType.Wagon;
            else if (blueprint.Name == "cTenderBlueprint")
                Type = VehicleType.Tender;
            else
            {
                if (!acceptReskin)
                {
                    throw new InvalidDataException("Reskin found but not accepted!");
                }
                Log.Debug("{name} is a reskin! Trying to fill out rest of the info from the vehicle itself.", DisplayName);
                IsReskin = true;
                ReskinProvider = Provider;
                ReskinProduct = Product;
                ReskinBlueprintId = BlueprintId;

                try
                {
                    XElement reskinAssetBpId = blueprint.Element("ReskinAssetBpId")!;
                    Provider = reskinAssetBpId.Descendants("Provider").First().Value;
                    Product = reskinAssetBpId.Descendants("Product").First().Value;
                    BlueprintId = reskinAssetBpId.Descendants("BlueprintID").First().Value;
                }
                catch (Exception)
                {
                    Log.Debug("Cannot get main vehicle information!");
                    throw new InvalidDataException("Cannot get vehicle information from reskin blueprint.");
                }

                string mainVehicleBinPath = Path.ChangeExtension(XmlPath, "bin");
                try
                {
                    AvailableVehicle mainVehicle = await CreateAsync(mainVehicleBinPath, false, cancellationToken: cancellationToken).ConfigureAwait(false);
                    Type = mainVehicle.Type;
                    EntityCount = mainVehicle.EntityCount;
                    CargoComponents = mainVehicle.CargoComponents;
                    NumberingList = mainVehicle.NumberingList;
                }
                catch (Exception e)
                {
                    Log.Debug("Exception caught loading main vehicle: {0}", e.Message);
                    throw;
                }

                Log.Debug("After loading main vehicle: Type={0}, EntityCount={1}, CargoCount={2}", Type, EntityCount, CargoCount);

                return;
            }

            EntityCount = document.Root.Descendants("cEntityContainerBlueprint-sChild").Count();

            CargoComponents = [];
            XElement? cargoDef = document.Root.Descendants("CargoDef").FirstOrDefault();
            if (cargoDef is not null)
            {
                foreach (var cBulkCargoDef in cargoDef.Elements())
                {
                    var capacity = cBulkCargoDef.Element("Capacity");
                    var tuple = ("0", "0000000000000000");
                    if (capacity is not null)
                    {
                        tuple = (
                            capacity.Value,
                            capacity.Attribute(Namespace + "alt_encoding")!.Value);
                    }
                    CargoComponents.Add(tuple);
                }
            }

            try
            {
                var location = document.Root.Descendants("NumberingList").FirstOrDefault()!.Element("cCSVContainer")!.Element("CsvFile")!.Value;
                NumberingList = VehicleAvailibility.GetNumberingList(location);
            }
            catch (Exception)
            {
                NumberingList = [];
            }
        }
    }

    private static XElement RebuildLocalisedString(Dictionary<string, string> entries)
    {
        var loc = new XElement("Localisation-cUserLocalisedString");
        foreach (var kv in entries)
        {
            var el = new XElement(kv.Key);
            el.SetAttributeValue(Namespace + "type", "cDeltaString");
            el.Value = kv.Value ?? "";
            loc.Add(el);
        }
        if (loc.Element("Other") is null)
        {
            loc.Add(new XElement("Other"));
        }
        if (loc.Element("Key") is null)
        {
            var keyEl = new XElement("Key");
            keyEl.SetAttributeValue(Namespace + "type", "cDeltaString");
            keyEl.Value = "";
            loc.Add(keyEl);
        }
        return loc;
    }
}
