using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace PowerOptionEditor
{
    static class SettingGuide
    {
        static readonly Lazy<Dictionary<Guid, string>> Aliases = new Lazy<Dictionary<Guid, string>>(LoadAliases);

        static Dictionary<Guid, string> LoadAliases()
        {
            var result = new Dictionary<Guid, string>();
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), "/aliases");
            start.UseShellExecute = false;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            start.CreateNoWindow = true;
            try
            {
                using (Process process = Process.Start(start))
                {
                    process.BeginErrorReadLine();
                    string line;
                    while ((line = process.StandardOutput.ReadLine()) != null)
                    {
                        string[] fields = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        Guid id;
                        if (fields.Length == 2 && Guid.TryParse(fields[0], out id)) result[id] = fields[1];
                    }
                }
            }
            catch (System.ComponentModel.Win32Exception) { }
            catch (IOException) { }
            return result;
        }

        public static string Alias(Guid id)
        {
            string value;
            return id != Guid.Empty && Aliases.Value.TryGetValue(id, out value) ? value : "";
        }

        public static string Hint(SettingRow row)
        {
            switch (row.Alias)
            {
                case "PERFEPP": return Ui.T("guide.epp");
                case "LATENCYHINTEPP": return Ui.T("guide.latency");
                case "PERFBOOSTPOL": return Ui.T("guide.policy");
                case "PERFBOOSTMODE": return Ui.T("guide.boost");
                case "PROCFREQMAX": return Ui.T("guide.frequency");
                case "CPMINCORES": return Ui.T("guide.parking");
                case "SMTUNPARKPOLICY": return Ui.T("guide.smt");
                case "PROCTHROTTLEMIN": return Ui.T("guide.minimum");
                case "PROCTHROTTLEMAX": return Ui.T("guide.maximum");
                case "PERFAUTONOMOUS": return Ui.T("guide.auto");
                default: return "";
            }
        }

        public static string Description(SettingRow row)
        {
            string hint = Hint(row);
            return hint.Length == 0 ? row.Description : hint + Environment.NewLine + row.Description;
        }

        public static string Details(SettingRow row, string source)
        {
            var text = new StringBuilder();
            text.AppendLine(source).AppendLine(row.GroupName + " / " + row.Name);
            text.AppendLine(row.Alias + " " + row.Setting);
            text.AppendLine(Ui.T("ac") + "  " + row.AcText + "    " + Ui.T("battery") + "  " + row.DcText);
            if (row.Overlay != null)
            {
                text.AppendLine(Ui.T("overlay.sources") + "  " + row.Overlay.Sources);
                text.AppendLine(Ui.T("overlay.ac") + "  " + row.Overlay.Base.AcText + "    " +
                    Ui.T("overlay.dc") + "  " + row.Overlay.Base.DcText);
            }
            if (row.HasAcDefault || row.HasDcDefault)
                text.AppendLine(Ui.T("default.ac") + "  " + row.AcDefaultText + "    " + Ui.T("default.battery") + "  " + row.DcDefaultText);
            text.AppendLine(Description(row));
            foreach (ValueChoice choice in row.Choices) text.AppendLine(choice.ToString());
            return text.ToString();
        }
    }
}
