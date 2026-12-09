using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Serilog;

namespace LocoSwap;
    public enum LsSerzStatus
    {
        Ok = 0,
        InvalidArgument = 1,
        IoError = 2,
        ParseError = 3,
        NotVehicle = 4,
        Panic = 5
    }

    public class NativeCargoMetadata
    {
        [JsonPropertyName("capacity")]
        public string Capacity { get; set; } = "0";
        [JsonPropertyName("altEncoding")]
        public string AltEncoding { get; set; } = "0000000000000000";
    }

    public class NativeReskinMetadata
    {
        [JsonPropertyName("provider")]
        public string Provider { get; set; } = "";
        [JsonPropertyName("product")]
        public string Product { get; set; } = "";
        [JsonPropertyName("blueprintId")]
        public string BlueprintId { get; set; } = "";
    }

    public class VehicleBinMetadata
    {
        [JsonPropertyName("blueprintKind")]
        public string BlueprintKind { get; set; } = "Unknown";
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";
        [JsonPropertyName("displayName")]
        public System.Collections.Generic.Dictionary<string, string> DisplayName { get; set; } = new();
        [JsonPropertyName("preferredDisplayName")]
        public string PreferredDisplayName { get; set; } = "";
        [JsonPropertyName("length")]
        public float Length { get; set; }
        [JsonPropertyName("entityCount")]
        public int EntityCount { get; set; }
        [JsonPropertyName("cargo")]
        public System.Collections.Generic.List<NativeCargoMetadata> Cargo { get; set; } = new();
        [JsonPropertyName("numberingListPath")]
        public string NumberingListPath { get; set; } = "";
        [JsonPropertyName("isReskin")]
        public bool IsReskin { get; set; }
        [JsonPropertyName("reskin")]
        public NativeReskinMetadata Reskin { get; set; }
    }

    [JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
    [JsonSerializable(typeof(VehicleBinMetadata))]
    [JsonSerializable(typeof(NativeCargoMetadata))]
    [JsonSerializable(typeof(NativeReskinMetadata))]
    internal partial class NativeSerzJsonContext : JsonSerializerContext { }

    static class NativeSerz
    {
        public readonly record struct NativeParseSuccess(VehicleBinMetadata Metadata);
        public readonly record struct NativeParseFailure(string Error);
        public union NativeParseResult(NativeParseSuccess, NativeParseFailure);

        public static bool UseNativeSerz = true;

        public static NativeParseResult ParseVehicleBin(string path, string language)
        {
            if (TryParseVehicleBin(path, language, out var metadata, out var error))
                return new NativeParseSuccess(metadata);
            return new NativeParseFailure(error ?? "unknown");
        }

        public static NativeParseResult ParseVehicleBytes(byte[] data, string language)
        {
            if (TryParseVehicleBytes(data, language, out var metadata, out var error))
                return new NativeParseSuccess(metadata);
            return new NativeParseFailure(error ?? "unknown");
        }

        [DllImport("locoswap_serz", CallingConvention = CallingConvention.Cdecl)]
        private static extern LsSerzStatus ls_serz_parse_vehicle_bin(IntPtr path, IntPtr language, out IntPtr outJson);

        [DllImport("locoswap_serz", CallingConvention = CallingConvention.Cdecl)]
        private static extern LsSerzStatus ls_serz_parse_vehicle_bytes(IntPtr data, UIntPtr len, IntPtr language, out IntPtr outJson);

        [DllImport("locoswap_serz", CallingConvention = CallingConvention.Cdecl)]
        private static extern void ls_serz_free_string(IntPtr ptr);

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public static bool TryParseVehicleBin(string path, string language, out VehicleBinMetadata metadata, out string error)
        {
            metadata = null;
            error = null;
            IntPtr pathPtr = IntPtr.Zero;
            IntPtr langPtr = IntPtr.Zero;
            IntPtr outPtr = IntPtr.Zero;
            try
            {
                pathPtr = Marshal.StringToCoTaskMemUTF8(path);
                langPtr = Marshal.StringToCoTaskMemUTF8(language ?? "");
                LsSerzStatus status = ls_serz_parse_vehicle_bin(pathPtr, langPtr, out outPtr);
                if (status != LsSerzStatus.Ok)
                {
                    error = $"native status {status}";
                    return false;
                }
                string json = Marshal.PtrToStringUTF8(outPtr);
                ls_serz_free_string(outPtr);
                outPtr = IntPtr.Zero;
                metadata = JsonSerializer.Deserialize(json, NativeSerzJsonContext.Default.VehicleBinMetadata);
                if (metadata is null)
                {
                    error = "null metadata";
                    return false;
                }
                return true;
            }
            catch (DllNotFoundException e)
            {
                error = e.Message;
                return false;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
            finally
            {
                if (outPtr != IntPtr.Zero) ls_serz_free_string(outPtr);
                if (pathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(pathPtr);
                if (langPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(langPtr);
            }
        }

        public static bool TryParseVehicleBytes(byte[] data, string language, out VehicleBinMetadata metadata, out string error)
        {
            metadata = null;
            error = null;
            IntPtr dataPtr = IntPtr.Zero;
            IntPtr langPtr = IntPtr.Zero;
            IntPtr outPtr = IntPtr.Zero;
            try
            {
                if (data is null || data.Length == 0)
                {
                    error = "empty data";
                    return false;
                }
                dataPtr = Marshal.AllocHGlobal(data.Length);
                Marshal.Copy(data, 0, dataPtr, data.Length);
                langPtr = Marshal.StringToCoTaskMemUTF8(language ?? "");
                LsSerzStatus status = ls_serz_parse_vehicle_bytes(dataPtr, (UIntPtr)data.Length, langPtr, out outPtr);
                if (status != LsSerzStatus.Ok)
                {
                    error = $"native status {status}";
                    return false;
                }
                string json = Marshal.PtrToStringUTF8(outPtr);
                ls_serz_free_string(outPtr);
                outPtr = IntPtr.Zero;
                metadata = JsonSerializer.Deserialize(json, NativeSerzJsonContext.Default.VehicleBinMetadata);
                return metadata is not null;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
            finally
            {
                if (outPtr != IntPtr.Zero) ls_serz_free_string(outPtr);
                if (dataPtr != IntPtr.Zero) Marshal.FreeHGlobal(dataPtr);
                if (langPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(langPtr);
            }
        }
    }
