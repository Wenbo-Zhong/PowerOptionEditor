using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace PowerOptionEditor
{
    static class Changes
    {
        sealed class Edit
        {
            public SchemeItem Plan;
            public SettingRow Row;
            public string Field;
            public uint Before, After;

            public string Key
            {
                get { return (Field == "hidden" ? "global" : Plan.Guid.ToString()) + "/" + Row.Profile + "/" + Row.Setting + "/" + Field; }
            }

            public uint Write(uint value)
            {
                if (Field == "hidden") return PowerCatalog.WriteHidden(Row, value != 0);
                return PowerCatalog.WriteIndex(Plan, Row, Field == "ac", value);
            }

            public Edit Reverse()
            {
                return new Edit { Plan = Plan, Row = Row, Field = Field, Before = After, After = Before };
            }
        }

        static List<Edit> pending, undo;
        static DateTime expires;
        static string token, snapshot, xml;

        public static object Export(Map args)
        {
            string id = Inventory.Arg(args, "snapshot");
            int offset = args.ContainsKey("offset") ? (int)args["offset"] : 0;
            if (id == "" && offset == 0)
            {
                var inventory = new Inventory();
                string path = Path.GetTempFileName();
                try
                {
                    PlanFile.Export(path, inventory.Rows);
                    xml = File.ReadAllText(path);
                    snapshot = Guid.NewGuid().ToString("N");
                }
                finally { File.Delete(path); }
            }
            else if (id != snapshot || offset > xml.Length) throw new ArgumentException("Invalid snapshot or offset");
            int end = Math.Min(offset + 12000, xml.Length);
            if (end < xml.Length && char.IsLowSurrogate(xml[end])) end--;
            return new { snapshot, offset, nextOffset = end < xml.Length ? (int?)end : null, xml = xml.Substring(offset, end - offset) };
        }

        static SettingRow Resolve(Inventory inventory, SchemeItem plan, Guid profile, string setting)
        {
            var rows = profile == Guid.Empty ? inventory.Settings(plan) : inventory.Overrides();
            return rows.SingleOrDefault(r => r.Profile == profile && (profile == Guid.Empty || r.ProfileScheme == plan.Guid)
                && Inventory.Matches(r, setting));
        }

        static uint Current(SettingRow row, string field)
        {
            if (row != null)
            {
                if (field == "hidden" && row.AttributesKnown && row.Profile == Guid.Empty) return row.Hidden ? 1u : 0u;
                if (field == "ac" && row.HasAc) return row.Ac;
                if (field == "dc" && row.HasDc) return row.Dc;
            }
            throw new ArgumentException("Missing setting or unavailable field: " + field);
        }

        static void Add(List<Edit> edits, SchemeItem plan, SettingRow row, string field, uint value)
        {
            uint before = Current(row, field);
            if (before == value) return;
            if (field != "hidden")
            {
                if (row.Choices.Count > 0 && !row.Choices.Exists(c => c.Value == value))
                    throw new ArgumentException("Unknown choice for " + row.Name);
                if (row.HasRange && (value < row.Min || value > row.Max ||
                    (row.Increment > 1 && (value - row.Min) % row.Increment != 0)))
                    throw new ArgumentException("Outside range or step for " + row.Name);
            }
            var edit = new Edit { Plan = plan, Row = row, Field = field, Before = before, After = value };
            if (edits.Exists(e => e.Key == edit.Key)) throw new ArgumentException("Duplicate change: " + edit.Key);
            edits.Add(edit);
        }

        public static object Preview(Map args, bool writable)
        {
            token = null;
            object[] changes = args["changes"] as object[];
            if (changes == null || changes.Length == 0 || changes.Length > 100) throw new ArgumentException("Expected 1–100 changes");
            var inventory = new Inventory();
            var edits = new List<Edit>();
            foreach (object item in changes)
            {
                Map change = item as Map;
                if (change == null || change.Keys.Except(new[] { "setting", "scheme", "profile", "ac", "dc", "hidden", "defaults" }).Any())
                    throw new ArgumentException("Invalid change");
                foreach (string key in new[] { "scheme", "profile", "setting" })
                    if (change.ContainsKey(key) && string.IsNullOrWhiteSpace(change[key] as string)) throw new ArgumentException(key);
                SchemeItem plan = inventory.Target(Inventory.Arg(change, "scheme"));
                Guid profile = change.ContainsKey("profile") ? Guid.Parse((string)change["profile"]) : Guid.Empty;
                if (change.ContainsKey("profile") && profile == Guid.Empty) throw new ArgumentException("Invalid profile");
                SettingRow row = Resolve(inventory, plan, profile, Inventory.Arg(change, "setting"));
                if (row == null) throw new ArgumentException("Unknown setting or scenario target");
                if (change.ContainsKey("defaults"))
                {
                    if (!true.Equals(change["defaults"]) || change.ContainsKey("ac") || change.ContainsKey("dc")
                        || (!row.HasAcDefault && !row.HasDcDefault)) throw new ArgumentException("Expected available defaults without explicit values");
                    if (row.HasAcDefault) Add(edits, plan, row, "ac", row.AcDefault);
                    if (row.HasDcDefault) Add(edits, plan, row, "dc", row.DcDefault);
                }
                else if (!change.ContainsKey("hidden") && !change.ContainsKey("ac") && !change.ContainsKey("dc"))
                    throw new ArgumentException("No value specified");
                foreach (string side in new[] { "ac", "dc" })
                    if (change.ContainsKey(side))
                    {
                        object value = change[side];
                        if (!(value is int || value is long)) throw new ArgumentException("Expected unsigned integer");
                        Add(edits, plan, row, side, Convert.ToUInt32(value));
                    }
                if (change.ContainsKey("hidden"))
                {
                    if (!(change["hidden"] is bool)) throw new ArgumentException("Expected boolean");
                    Add(edits, plan, row, "hidden", (bool)change["hidden"] ? 1u : 0u);
                }
            }
            return Stage(edits, writable, 0);
        }

        public static object Import(string text, bool writable)
        {
            token = null;
            var doc = new XmlDocument { XmlResolver = null };
            using (var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                doc.Load(reader);
            var inventory = new Inventory();
            var edits = new List<Edit>();
            int skipped = 0;
            XmlNodeList nodes = doc.SelectNodes("/root/subgroup/setting/*[self::acindex or self::dcindex]");
            if (nodes.Count == 0) throw new ArgumentException("No power indices found");
            foreach (XmlElement node in nodes)
            {
                Guid id = Guid.Parse(node.GetAttribute("scheme"));
                var plan = inventory.Plans.Find(p => p.Guid == id);
                var setting = (XmlElement)node.ParentNode;
                Guid group = Guid.Parse(((XmlElement)setting.ParentNode).GetAttribute("guid"));
                if (group == PowerCatalog.NoSubgroup) group = Guid.Empty;
                Guid key = Guid.Parse(setting.GetAttribute("guid"));
                var row = plan == null ? null : inventory.Settings(plan).Find(r => r.Setting == key && r.Subgroup == group);
                string field = node.Name == "acindex" ? "ac" : "dc";
                if (row == null || !(field == "ac" ? row.HasAc : row.HasDc)) { skipped++; continue; }
                Add(edits, plan, row, field, uint.Parse(node.GetAttribute("value"), System.Globalization.CultureInfo.InvariantCulture));
            }
            return Stage(edits, writable, skipped);
        }

        static object Stage(List<Edit> edits, bool writable, int skipped)
        {
            pending = edits;
            expires = DateTime.UtcNow.AddMinutes(5);
            token = writable && edits.Count > 0 ? Guid.NewGuid().ToString("N") : null;
            return new { token, skipped, count = edits.Count, changes = edits.Select(e => new {
                key = e.Key, name = e.Row.Name, field = e.Field, before = e.Before, after = e.After }) };
        }

        public static object Rollback()
        {
            if (undo == null) throw new InvalidOperationException("No previous batch in this session");
            return Stage(undo, true, 0);
        }

        static void Verify(List<Edit> edits)
        {
            var inventory = new Inventory();
            foreach (Edit edit in edits)
            {
                var plan = inventory.Target(edit.Plan.Guid.ToString());
                var row = Resolve(inventory, plan, edit.Row.Profile, edit.Row.Setting.ToString());
                if (Current(row, edit.Field) != edit.Before) throw new InvalidOperationException("Value changed: " + edit.Key);
            }
        }

        static uint Reactivate(List<Edit> edits, bool overlays)
        {
            return edits.Any(e => e.Row.Profile == Guid.Empty && e.Field != "hidden")
                ? PowerCatalog.ReapplyActiveSettings(overlays) : Native.Ok;
        }

        static string SaveOriginals(List<Edit> edits)
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PowerOptionEditor", "Backups");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".json");
            var changes = edits.Select(e => {
                var item = new Map { { "scheme", e.Plan.Guid }, { "setting", e.Row.Setting } };
                if (e.Row.Profile != Guid.Empty) item.Add("profile", e.Row.Profile);
                item.Add(e.Field, e.Field == "hidden" ? (object)(e.Before != 0) : e.Before);
                return item;
            }).ToArray();
            File.WriteAllText(path, Server.Encode(new { changes }));
            return path;
        }

        public static object Apply(string supplied)
        {
            if (token == null || supplied != token || DateTime.UtcNow >= expires) throw new ArgumentException("Preview again");
            token = null;
            using (var mutex = new Mutex(false, @"Local\PowerOptionEditor.Mcp.Write"))
            {
                try { if (!mutex.WaitOne(0)) throw new InvalidOperationException("Another batch is being applied"); }
                catch (AbandonedMutexException) { }
                try
                {
                    Verify(pending);
                    var inventory = new Inventory();
                    string backup = SaveOriginals(pending);
                    var reverse = new List<Edit>();
                    try
                    {
                        foreach (Edit edit in pending)
                        {
                            uint rc = edit.Write(edit.After);
                            if (rc != Native.Ok) throw new InvalidOperationException(edit.Key + " " + Native.ErrorText(rc));
                            reverse.Insert(0, edit.Reverse());
                        }
                        uint status = Reactivate(pending, inventory.HasOverlays);
                        if (status != Native.Ok) throw new InvalidOperationException(Native.ErrorText(status));
                        Verify(reverse);
                        undo = reverse;
                        return new { written = pending.Count, verified = true, backup, rollback = "preview_power_rollback" };
                    }
                    catch (Exception ex)
                    {
                        var failed = new List<string>();
                        foreach (Edit edit in reverse)
                        {
                            try
                            {
                                Verify(new List<Edit> { edit });
                                if (edit.Write(edit.After) != Native.Ok) failed.Add(edit.Key);
                            }
                            catch (Exception) { failed.Add(edit.Key); }
                        }
                        if (Reactivate(reverse, inventory.HasOverlays) != Native.Ok) failed.Add("reactivation");
                        throw new InvalidOperationException(ex.Message + " Backup: " + backup + " Rollback failures: " + Server.Encode(failed));
                    }
                }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
