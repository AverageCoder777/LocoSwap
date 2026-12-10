using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Serilog;

namespace LocoSwap;

public sealed partial class XmlDocumentLoader
{
    public static XDocument Load(string path)
    {
        try
        {
            XDocument document = XDocument.Load(path);
            return document;
        }
        catch (XmlException)
        {
            Log.Debug("Malformed XML document detected at {0}", path);
        }

        string xmlContent = File.ReadAllText(path, Encoding.UTF8);
        xmlContent = RegexHelpers.InvalidXmlCharsRegex().Replace(xmlContent, string.Empty);

        return XDocument.Parse(xmlContent);
    }
}
