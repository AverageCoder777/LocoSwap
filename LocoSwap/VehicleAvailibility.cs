using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Serilog;

namespace LocoSwap
{
    public struct VehicleAvailibilityResult
    {
        public bool Available;
        public bool InApFile;
        public string ApPath;
        public string PathWithinAp;
    }
    static class VehicleAvailibility
    {
        private static ConcurrentDictionary<string, VehicleAvailibilityResult> _vehicleTable;
        private static ConcurrentDictionary<string, string> _vehicleImageTable;
        private static ConcurrentDictionary<string, string> _vehicleDisplayNameTable;
        private static ConcurrentDictionary<string, List<string>> _numberingListCache;

        static VehicleAvailibility()
        {
            _vehicleTable = new ConcurrentDictionary<string, VehicleAvailibilityResult>();
            _vehicleImageTable = new ConcurrentDictionary<string, string>();
            _vehicleDisplayNameTable = new ConcurrentDictionary<string, string>();
            _numberingListCache = new ConcurrentDictionary<string, List<string>>();
        }

        public static string GetVehicleImage(Vehicle vehicle)
        {
            var xmlPath = vehicle.XmlPath;
            if (vehicle.IsReskin) xmlPath = vehicle.ReskinXmlPath;
            if (_vehicleImageTable.ContainsKey(xmlPath))
            {
                return _vehicleImageTable[xmlPath];
            }

            var availibility = IsVehicleAvailable(vehicle);
            if (!availibility.Available)
            {
                _vehicleImageTable[xmlPath] = "/LocoSwap;component/Resources/PreviewNotAvailable.png";
                return _vehicleImageTable[xmlPath];
            }

            if (!availibility.InApFile)
            {
                var vehicleDirectory = new FileInfo(Path.Combine(Properties.Settings.Default.TsPath, "Assets", xmlPath)).Directory.FullName;
                var imagePath = Path.Combine(vehicleDirectory, "LocoInformation", "image.png");
                if (File.Exists(imagePath)) _vehicleImageTable[xmlPath] = imagePath;
                else _vehicleImageTable[xmlPath] = "/LocoSwap;component/Resources/PreviewNotAvailable.png";

                return _vehicleImageTable[xmlPath];
            }

            try
            {
                using (var zipFile = ZipFile.OpenRead(availibility.ApPath))
                {
                    var components = availibility.PathWithinAp.Split('/');
                    var componentsList = components.ToList();
                    componentsList.RemoveAt(componentsList.Count - 1);
                    componentsList.Add("LocoInformation");
                    componentsList.Add("image.png");
                    var imageEntry = zipFile.Entries.FirstOrDefault(entry => entry.FullName == string.Join("/", componentsList));
                    if (imageEntry == null)
                    {
                        _vehicleImageTable[xmlPath] = "/LocoSwap;component/Resources/PreviewNotAvailable.png";
                        return _vehicleImageTable[xmlPath];
                    }
                    var extractPath = Path.Combine(
                        Utilities.GetTempDir(),
                        "image-" + Utilities.StaticRandom.Instance.Next(10000, 99999).ToString() + ".png");

                    Utilities.RemoveFile(extractPath);
                    using (var fileStream = new FileStream(extractPath, FileMode.Create))
                    {
                        imageEntry.Open().CopyTo(fileStream);
                        fileStream.Flush();
                    }

                    _vehicleImageTable[xmlPath] = extractPath;
                    return extractPath;
                }
            }
            catch (Exception e)
            {
                Log.Debug("GetVehicleImage: Could not extract image from .ap file! {0}", e);

                _vehicleImageTable[xmlPath] = "/LocoSwap;component/Resources/PreviewNotAvailable.png";
                return _vehicleImageTable[xmlPath];
            }
        }

        public static string GetVehicleDisplayName(Vehicle vehicle)
        {
            if (_vehicleDisplayNameTable.ContainsKey(vehicle.XmlPath)) return _vehicleDisplayNameTable[vehicle.XmlPath];
            Log.Debug("GetVehicleDisplayName: {0} is not in table, looking up..", vehicle.XmlPath);
            var binPath = Path.ChangeExtension(vehicle.XmlPath, "bin");
            try
            {
                AvailableVehicle actualVehicle = new(binPath);
                _vehicleDisplayNameTable[vehicle.XmlPath] = actualVehicle.DisplayName;
            }
            catch (Exception)
            {
                _vehicleDisplayNameTable[vehicle.XmlPath] = vehicle.Name;
            }
            return _vehicleDisplayNameTable[vehicle.XmlPath];
        }

        public static List<string> GetNumberingList(string location)
        {
            if (_numberingListCache.TryGetValue(location, out var cached))
            {
                return cached;
            }
            var dcsvPath = Path.Combine(Properties.Settings.Default.TsPath, "Assets", location) + ".dcsv";
            if (!File.Exists(dcsvPath))
            {
                var components = location.Split('\\');
                if (components.Length < 3) throw new Exception("Numbering list not found");
                var apDirectory = Path.Combine(Properties.Settings.Default.TsPath, "Assets", components[0], components[1]);
                var apFiles = Directory.GetFiles(apDirectory, "*.ap", SearchOption.TopDirectoryOnly);
                bool found = false;
                foreach (var ap in apFiles)
                {
                    try
                    {
                        using (var zipFile = ZipFile.OpenRead(ap))
                        {
                            var dcsvEntry = zipFile.Entries.FirstOrDefault(entry => entry.FullName == string.Join("/", components.Skip(2)) + ".dcsv");
                            if (dcsvEntry == null) continue;
                            dcsvPath = Path.Combine(Utilities.GetTempDir(), Path.GetFileName(dcsvPath));
                            Utilities.RemoveFile(dcsvPath);
                            dcsvEntry.ExtractToFile(dcsvPath, true);
                            found = true;
                            break;
                        }
                    }
                    catch (Exception)
                    {

                    }
                }
                if (!found) throw new Exception("Numbering list not found");
            }
            List<string> list = [];
            XDocument dcsv = XmlDocumentLoader.Load(dcsvPath);
            IEnumerable<XElement> cCSVItems = dcsv.Descendants("cCSVItem");
            foreach (XElement cCSVItem in cCSVItems)
            {
                if (cCSVItem.Element("Name") == null) continue;
                list.Add(cCSVItem.Element("Name").Value);
            }
            _numberingListCache[location] = list;
            return _numberingListCache[location];
        }

        public static VehicleAvailibilityResult IsVehicleAvailable(Vehicle vehicle)
        {
            VehicleAvailibilityResult ret = new()
            {
                Available = false,
                InApFile = false,
                ApPath = null,
                PathWithinAp = null
            };
            if (vehicle.IsReskin)
            {
                Vehicle reskinAsVehicle = new(vehicle.ReskinProvider, vehicle.ReskinProduct, vehicle.ReskinBlueprintId, "Reskin", 0);
                Log.Debug("IsVehicleAvailable: check for reskin {0}", reskinAsVehicle.XmlPath);
                VehicleAvailibilityResult reskinAvailability = IsVehicleAvailable(reskinAsVehicle);
                if (!reskinAvailability.Available)
                {
                    return ret;
                }
            }
            if (_vehicleTable.ContainsKey(vehicle.XmlPath))
            {
                return _vehicleTable[vehicle.XmlPath];
            }
            var xmlPath = vehicle.FullXmlPath;
            var binPath = Path.ChangeExtension(xmlPath, "bin");
            if (File.Exists(binPath))
            {
                ret.Available = true;
                _vehicleTable[vehicle.XmlPath] = ret;
                return ret;
            }

            var apDirectory = Path.Combine(Properties.Settings.Default.TsPath, "Assets", vehicle.Provider, vehicle.Product);
            if (Directory.Exists(apDirectory))
            {
                var apFiles = Directory.GetFiles(apDirectory, "*.ap");
                var found = false;
                string foundApPath = "";
                var binName = Path.ChangeExtension(vehicle.BlueprintId, "bin").Replace('\\', '/');
                foreach (var apPath in apFiles)
                {
                    var result = false;
                    try
                    {
                        using (var zipFile = ZipFile.OpenRead(apPath))
                        {
                            result = zipFile.Entries.Any(entry => entry.FullName.Equals(binName, StringComparison.OrdinalIgnoreCase));
                        }
                    }
                    catch (InvalidDataException)
                    {
                        Debug.WriteLine("Error while reading zip file: " + apPath);
                    }

                    if (result)
                    {
                        found = true;
                        foundApPath = apPath;
                        break;
                    }
                }
                if (found)
                {
                    ret.Available = true;
                    ret.InApFile = true;
                    ret.ApPath = foundApPath;
                    ret.PathWithinAp = binName;
                    _vehicleTable[vehicle.XmlPath] = ret;
                    return ret;
                }
            }

            _vehicleTable[vehicle.XmlPath] = ret;
            return ret;
        }

        public static void MarkAvailable(Vehicle vehicle, bool inApFile, string apPath, string pathWithinAp)
        {
            var ret = new VehicleAvailibilityResult
            {
                Available = true,
                InApFile = inApFile,
                ApPath = apPath,
                PathWithinAp = pathWithinAp
            };
            _vehicleTable[vehicle.XmlPath] = ret;
        }

        public static void ClearTable()
        {
            _vehicleTable.Clear();
            _vehicleImageTable.Clear();
            _vehicleDisplayNameTable.Clear();
            _numberingListCache.Clear();
        }
    }
}
