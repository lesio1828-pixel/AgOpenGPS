using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;

namespace AgOpenGPS
{
    /// <summary>
    /// Local cache of explicitly reviewed label-use records. Import replaces
    /// the cache as one atomic file operation; no network access is performed.
    /// </summary>
    internal static class AgroChemLabelCatalog
    {
        private static string CatalogPath
        {
            get
            {
                string folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "AgOpenGPS", "AgroChem");
                Directory.CreateDirectory(folder);
                return Path.Combine(folder, "label-catalog.xml");
            }
        }

        public static IList<AgroChemLabelUse> Load()
        {
            string path = CatalogPath;
            if (!File.Exists(path)) return new List<AgroChemLabelUse>();

            var serializer = new XmlSerializer(typeof(List<AgroChemLabelUse>));
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                return (List<AgroChemLabelUse>)serializer.Deserialize(stream);
        }

        public static void Replace(IList<AgroChemLabelUse> records)
        {
            if (records == null) throw new ArgumentNullException(nameof(records));

            string path = CatalogPath;
            string temporaryPath = path + ".tmp";
            if (File.Exists(path))
            {
                string archiveFolder = Path.Combine(Path.GetDirectoryName(path), "archive");
                Directory.CreateDirectory(archiveFolder);
                string archiveName = "label-catalog-" + DateTime.Now.ToString("yyyyMMdd-HHmmssfff", System.Globalization.CultureInfo.InvariantCulture) + ".xml";
                File.Copy(path, Path.Combine(archiveFolder, archiveName), false);
            }
            var copy = new List<AgroChemLabelUse>(records);
            var serializer = new XmlSerializer(typeof(List<AgroChemLabelUse>));

            try
            {
                using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    serializer.Serialize(stream, copy);

                if (File.Exists(path))
                    File.Replace(temporaryPath, path, null);
                else
                    File.Move(temporaryPath, path);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }
    }
}
