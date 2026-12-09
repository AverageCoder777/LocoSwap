using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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
            return XmlDocumentLoader.Load(BinToXml(binPath));
        }

        public static async Task<XDocument> LoadAsync(string binPath, CancellationToken cancellationToken = default)
        {
            string xmlPath = await BinToXmlAsync(binPath, cancellationToken);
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

            if (!binPath.StartsWith(Utilities.GetTempDir()))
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
                throw new Exception($"serz failed ({exitCode}): {stderr}");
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

            using FileStream stream = new(xmlPath, FileMode.Create);
            using (XmlWriter writer = XmlWriter.Create(stream, xmlWriterSettings))
            {
                document.Save(writer);
            }
            stream.Flush();

            ProcessStartInfo saveStartInfo = CreateStartInfo(xmlPath);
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
            if (saveOutput.ExitStatus.ExitCode != 0)
            {
                Log.Warning("serz failed ({ExitCode}): {Stderr}", saveOutput.ExitStatus.ExitCode, stderr);
                throw new Exception($"serz failed ({saveOutput.ExitStatus.ExitCode}): {stderr}");
            }
            if (!string.IsNullOrWhiteSpace(stderr))
                Log.Warning("serz stderr: {Stderr}", stderr);

            return;
        }
    }
