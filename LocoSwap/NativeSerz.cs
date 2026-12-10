using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LocoSwap;

internal enum LsSerzStatus
{
    Ok = 0,
    InvalidArgument = 1,
    IoError = 2,
    ParseError = 3,
    NotVehicle = 4,
    Panic = 5
}

internal sealed class NativeCargoMetadata
{
    [JsonPropertyName("capacity")]
    public string Capacity { get; set; } = "0";
    [JsonPropertyName("altEncoding")]
    public string AltEncoding { get; set; } = "0000000000000000";
}

internal sealed class NativeReskinMetadata
{
    [JsonPropertyName("provider")]
    public string Provider { get; set; } = "";
    [JsonPropertyName("product")]
    public string Product { get; set; } = "";
    [JsonPropertyName("blueprintId")]
    public string BlueprintId { get; set; } = "";
}

internal sealed class VehicleBinMetadata
{
    [JsonPropertyName("blueprintKind")]
    public string BlueprintKind { get; set; } = "Unknown";
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";
    [JsonPropertyName("displayName")]
    public Dictionary<string, string> DisplayName { get; } = [];
    [JsonPropertyName("preferredDisplayName")]
    public string PreferredDisplayName { get; set; } = "";
    [JsonPropertyName("length")]
    public float Length { get; set; }
    [JsonPropertyName("entityCount")]
    public int EntityCount { get; set; }
    [JsonPropertyName("cargo")]
    public List<NativeCargoMetadata> Cargo { get; set; } = new();
    [JsonPropertyName("numberingListPath")]
    public string NumberingListPath { get; set; } = "";
    [JsonPropertyName("isReskin")]
    public bool IsReskin { get; set; }
    [JsonPropertyName("reskin")]
    public NativeReskinMetadata? Reskin { get; set; }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(VehicleBinMetadata))]
[JsonSerializable(typeof(NativeCargoMetadata))]
[JsonSerializable(typeof(NativeReskinMetadata))]
internal sealed partial class NativeSerzJsonContext : JsonSerializerContext { }

internal static partial class NativeSerz
{
    internal readonly record struct NativeParseSuccess(VehicleBinMetadata Metadata);
    internal readonly record struct NativeParseFailure(string Error);
    internal readonly union NativeParseResult(NativeParseSuccess, NativeParseFailure);
    public static bool UseNativeSerz = true;

    public static NativeParseResult ParseVehicleBin(string path, string language)
    {
        if (TryParseVehicleBin(path, language, out var metadata, out var error))
            return new NativeParseSuccess(metadata!);
        return new NativeParseFailure(error ?? "unknown");
    }

    public static NativeParseResult ParseVehicleBytes(byte[] data, string language)
    {
        if (TryParseVehicleBytes(data, language, out var metadata, out var error))
            return new NativeParseSuccess(metadata!);
        return new NativeParseFailure(error ?? "unknown");
    }
    #pragma warning disable CA5393
    [LibraryImport("locoswap_serz")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial LsSerzStatus ls_serz_parse_vehicle_bin(IntPtr path, IntPtr language, out IntPtr outJson);

    [LibraryImport("locoswap_serz")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial LsSerzStatus ls_serz_parse_vehicle_bytes(IntPtr data, UIntPtr len, IntPtr language, out IntPtr outJson);

    [LibraryImport("locoswap_serz")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial void ls_serz_free_string(IntPtr ptr);
    #pragma warning restore CA5393

    public static bool TryParseVehicleBin(string path, string language, out VehicleBinMetadata? metadata, out string? error)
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
            string json = Marshal.PtrToStringUTF8(outPtr) ?? string.Empty;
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

    public static bool TryParseVehicleBytes(byte[] data, string language, out VehicleBinMetadata? metadata, out string? error)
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
            string json = Marshal.PtrToStringUTF8(outPtr) ?? string.Empty;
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

    public static bool TryParseBinToXml(string path, out string? xml, out string? error)
    {
        xml = null;
        error = null;
        IntPtr pathPtr = IntPtr.Zero;
        IntPtr outPtr = IntPtr.Zero;
        try
        {
            pathPtr = Marshal.StringToCoTaskMemUTF8(path);
            LsSerzStatus status = ls_serz_parse_bin_to_xml(pathPtr, out outPtr);
            if (status != LsSerzStatus.Ok)
            {
                error = $"native status {status}";
                return false;
            }
            xml = Marshal.PtrToStringUTF8(outPtr);
            if (string.IsNullOrEmpty(xml))
            {
                error = "empty xml";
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
        }
    }

    #pragma warning disable CA5393
    [LibraryImport("locoswap_serz")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial LsSerzStatus ls_serz_parse_bin_to_xml(IntPtr path, out IntPtr outXml);
    #pragma warning restore CA5393
}
