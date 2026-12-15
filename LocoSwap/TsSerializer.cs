using System.Diagnostics;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Serilog;

namespace LocoSwap;

static class TsSerializer
{
    private static ProcessStartInfo CreateStartInfo(string path)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = Utilities.GetSerzPath(),
            Arguments = "\"" + path + "\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        return startInfo;
    }
    public static XDocument Load(string binPath)
    {
        if (NativeSerz.UseNativeSerz && NativeSerz.TryParseBinToXml(binPath, out string? xml, out _) && xml is not null)
        {
            try
            {
                return XDocument.Parse(xml);
            }
            catch (XmlException)
            {
                Log.Debug("Native serz XML parse failed for {0}, falling back to serz.exe", binPath);
            }
        }
        return XmlDocumentLoader.Load(BinToXml(binPath));
    }

    public static async Task<XDocument> LoadAsync(string binPath, CancellationToken cancellationToken = default)
    {
        if (NativeSerz.UseNativeSerz)
        {
            string? xml = await Task.Run(() =>
            {
                if (NativeSerz.TryParseBinToXml(binPath, out string? nativeXml, out _) && nativeXml is not null)
                {
                    return nativeXml;
                }
                return null;
            }, cancellationToken).ConfigureAwait(false);

            if (xml is not null)
            {
                try
                {
                    return XDocument.Parse(xml);
                }
                catch (XmlException)
                {
                    Log.Debug("Native serz XML parse failed for {0}, falling back to serz.exe", binPath);
                }
            }
        }

        string xmlPath = await BinToXmlAsync(binPath, cancellationToken).ConfigureAwait(false);
        return XmlDocumentLoader.Load(xmlPath);
    }

    public static string BinToXml(string binPath)
    {
        return BinToXmlAsync(binPath).GetAwaiter().GetResult();
    }

    public static async Task<string> BinToXmlAsync(string binPath, CancellationToken cancellationToken = default)
    {
        FileInfo binInfo = new(binPath);
        string baseName = Path.GetFileNameWithoutExtension(binInfo.Name);
        string tempName = $"{baseName}-{Random.Shared.Next(10000, 99999)}.bin";

        string tempBinPath;
        string tempXmlPath;

        if (!binPath.StartsWith(Utilities.GetTempDir(), StringComparison.OrdinalIgnoreCase))
        {
            tempBinPath = Path.Combine(Utilities.GetTempDir(), tempName);
            tempXmlPath = Path.ChangeExtension(tempBinPath, "xml");
            Utilities.RemoveFile(tempBinPath);
            Utilities.RemoveFile(tempXmlPath);

            File.Copy(binPath, tempBinPath);
        }
        else
        {
            tempBinPath = binPath;
            tempXmlPath = Path.ChangeExtension(tempBinPath, "xml");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(60000);

        ProcessStartInfo startInfo = CreateStartInfo(tempBinPath);
        // Set working directory to temp dir so serz.exe can find the bin file by relative path
        startInfo.WorkingDirectory = Path.GetDirectoryName(tempBinPath)!;
        ProcessTextOutput output;
        try
        {
            output = await Process.RunAndCaptureTextAsync(startInfo, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
                throw;
            throw new TimeoutException($"serz timed out for {binPath}");
        }

        string stdout = output.StandardOutput;
        string stderr = output.StandardError;
        int exitCode = output.ExitStatus.ExitCode;
        if (exitCode != 0)
        {
            Log.Warning("serz failed ({ExitCode}): {Stderr}", exitCode, stderr);
            throw new InvalidOperationException($"serz failed ({exitCode}): {stderr}");
        }
        // serz.exe has a bug: returns exit code 0 even when it fails to open input file
        if (stdout.Contains("Could not open input file", StringComparison.OrdinalIgnoreCase))
        {
            Log.Error("serz.exe reported 'Could not open input file' but returned exit code 0");
            throw new InvalidOperationException("serz.exe could not open input file (bug: returns exit code 0 on failure)");
        }
        if (!string.IsNullOrWhiteSpace(stderr))
            Log.Warning("serz stderr: {Stderr}", stderr);

        return tempXmlPath;
    }

    public static void Save(XDocument document, string path)
    {
        string xmlPath = Path.ChangeExtension(path, "xml");
        Utilities.RemoveFile(xmlPath);
        Utilities.RemoveFile(path);

        XmlWriterSettings xmlWriterSettings = new()
        {
            Indent = true,
            IndentChars = "\t",
            Encoding = new UTF8Encoding(false),
            NewLineHandling = NewLineHandling.None
        };

        using (FileStream stream = new(xmlPath, FileMode.Create))
        using (XmlWriter writer = XmlWriter.Create(stream, xmlWriterSettings))
        {
            document.Save(writer);
        }

        // Verify XML file was created and is accessible
        if (!File.Exists(xmlPath))
        {
            throw new InvalidOperationException($"Failed to create XML file at: {xmlPath}");
        }

        ProcessStartInfo saveStartInfo = CreateStartInfo(xmlPath);
        // Set working directory to temp dir so serz.exe can find the XML file by relative path
        saveStartInfo.WorkingDirectory = Path.GetDirectoryName(xmlPath)!;
        ProcessTextOutput saveOutput;
        try
        {
            saveOutput = Process.RunAndCaptureText(saveStartInfo, TimeSpan.FromMilliseconds(60000));
        }
        catch (TimeoutException)
        {
            throw new TimeoutException("serz timed out");
        }
        string stdout = saveOutput.StandardOutput;
        string stderr = saveOutput.StandardError;
        Log.Debug("Serz output: {0}", stdout);
        Log.Debug("Serz stderr: {0}", stderr);
        Log.Debug("Serz exit code: {0}", saveOutput.ExitStatus.ExitCode);
        if (saveOutput.ExitStatus.ExitCode != 0)
        {
            Log.Warning("serz failed ({ExitCode}): {Stderr}", saveOutput.ExitStatus.ExitCode, stderr);
            throw new InvalidOperationException($"serz failed ({saveOutput.ExitStatus.ExitCode}): {stderr}");
        }
        // serz.exe has a bug: returns exit code 0 even when it fails to open input file
        // Check stdout for error message
        if (stdout.Contains("Could not open input file", StringComparison.OrdinalIgnoreCase))
        {
            Log.Error("serz.exe reported 'Could not open input file' but returned exit code 0");
            throw new InvalidOperationException("serz.exe could not open input XML file (bug: returns exit code 0 on failure)");
        }
        if (!string.IsNullOrWhiteSpace(stderr))
            Log.Warning("serz stderr: {Stderr}", stderr);

        // Verify the binary file was actually created
        if (!File.Exists(path))
        {
            Log.Error("serz completed but binary file was not created at: {0}", path);
            throw new InvalidOperationException($"serz completed but binary file was not created at: {path}");
        }
    }
}
