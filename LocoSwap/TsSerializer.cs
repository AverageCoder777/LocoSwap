using Serilog;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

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

        public static string BinToXml(string binPath)
        {
            FileInfo binInfo = new FileInfo(binPath);
            string baseName = Path.GetFileNameWithoutExtension(binInfo.Name);
            string tempName = string.Format("{0}-{1}.bin", baseName, Utilities.StaticRandom.Instance.Next(10000, 99999));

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

            Process serz = InvokeSerz(tempBinPath);
            string stdout = serz.StandardOutput.ReadToEnd();
            string stderr = serz.StandardError.ReadToEnd();
            serz.WaitForExit();
            int exitCode = serz.ExitCode;
            serz.Dispose();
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

            XmlWriterSettings xmlWriterSettings = new XmlWriterSettings
            {
                Indent = true,
                IndentChars = "\t",
                Encoding = new UTF8Encoding(false),
                NewLineHandling = NewLineHandling.None
            };

            FileStream stream = new FileStream(xmlPath, FileMode.Create);
            using (XmlWriter writer = XmlWriter.Create(stream, xmlWriterSettings))
            {
                document.Save(writer);
            }
            stream.Flush();
            stream.Close();

            using (Process serz = InvokeSerz(xmlPath))
            {
                string stdout = serz.StandardOutput.ReadToEnd();
                string stderr = serz.StandardError.ReadToEnd();
                serz.WaitForExit();
                Log.Debug("Serz output: {0}", stdout);
                if (serz.ExitCode != 0)
                {
                    Log.Warning("serz failed ({ExitCode}): {Stderr}", serz.ExitCode, stderr);
                    throw new Exception($"serz failed ({serz.ExitCode}): {stderr}");
                }
                if (!string.IsNullOrWhiteSpace(stderr))
                    Log.Warning("serz stderr: {Stderr}", stderr);
            }

            return;
        }
    }
}
