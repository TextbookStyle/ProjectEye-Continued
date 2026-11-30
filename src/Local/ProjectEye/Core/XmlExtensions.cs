using System;
using System.IO;
using System.Xml;
using System.Xml.Serialization;

namespace ProjectEye.Core
{
    public class XmlExtensions
    {
        private readonly string file;
        public XmlExtensions(string file)
        {
            this.file = file;
        }
        public object ToModel(Type type)
        {
            try
            {
                XmlSerializer serializer = new XmlSerializer(type);
                XmlReader xmlReader = XmlReader.Create(file);
                if (serializer.CanDeserialize(xmlReader))
                {
                    var des = serializer.Deserialize(xmlReader);
                    xmlReader.Dispose();
                    return des;
                }
                else
                {
                    xmlReader.Dispose();
                    return null;
                }
            }
            catch (Exception e)
            {
                LogHelper.Warning(e.ToString());
                return null;
            }

        }
        public bool Save(object data)
        {
            string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                string dir = Path.GetDirectoryName(file);
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                XmlSerializer serializer = new XmlSerializer(data.GetType());
                using (var writer = new StreamWriter(temporary))
                {
                    serializer.Serialize(writer, data);
                }
                if (File.Exists(file)) File.Replace(temporary, file, null);
                else File.Move(temporary, file);
                return true;
            }
            catch (Exception e)
            {
                LogHelper.Warning(e.ToString());
                return false;
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (IOException error) { LogHelper.Warning(error.ToString()); }
                catch (UnauthorizedAccessException error) { LogHelper.Warning(error.ToString()); }
            }
        }
    }
}
