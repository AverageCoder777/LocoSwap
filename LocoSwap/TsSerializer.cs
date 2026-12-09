using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using Serilog;

namespace LocoSwap
{
    static class TsSerializer
    {
        private static Process InvokeSerz(string path)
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

            Process process = new Process
            {
                StartInfo = startInfo,
                EnableRaisingEvents = true
            };

            process.Start();
            return process;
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
            string tempName = string.Format("{0}-{1}.bin", baseName, Random.Shared.Next(10000, 99999));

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

            using Process serz = InvokeSerz(tempBinPath);
            var stdoutTask = serz.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = serz.StandardError.ReadToEndAsync(cancellationToken);

            try
            {
                var exitTask = serz.WaitForExitAsync(cancellationToken);
                var delayTask = Task.Delay(60000, cancellationToken);
                var winner = await Task.WhenAny(exitTask, delayTask).ConfigureAwait(false);
                if (winner == delayTask)
                {
                    try { serz.Kill(true); } catch { }
                    throw new TimeoutException($"serz timed out for {binPath}");
                }
                cancellationToken.ThrowIfCancellationRequested();
                await exitTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { serz.Kill(true); } catch { }
                throw;
            }

            string stdout = await stdoutTask.ConfigureAwait(false);
            string stderr = await stderrTask.ConfigureAwait(false);
            int exitCode = serz.ExitCode;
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

            using Process serz = InvokeSerz(xmlPath);
            var stdoutTask = serz.StandardOutput.ReadToEndAsync();
            var stderrTask = serz.StandardError.ReadToEndAsync();
            if (!serz.WaitForExit(60000))
            {
                try { serz.Kill(true); } catch { }
                try { serz.WaitForExit(5000); } catch { }
                throw new TimeoutException($"serz timed out");
            }
            string stdout = stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();
            Log.Debug("Serz output: {0}", stdout);
            if (serz.ExitCode != 0)
            {
                Log.Warning("serz failed ({ExitCode}): {Stderr}", serz.ExitCode, stderr);
                throw new Exception($"serz failed ({serz.ExitCode}): {stderr}");
            }
            if (!string.IsNullOrWhiteSpace(stderr))
                Log.Warning("serz stderr: {Stderr}", stderr);

            return;
        }
    }
}
