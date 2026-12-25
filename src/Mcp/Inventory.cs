using System;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Win32;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace PowerOptionEditor
{
    sealed class Inventory
    {
        public readonly List<SchemeItem> Plans;
        public readonly SchemeItem Scheme;
        public readonly List<SettingRow> Rows;
        public readonly bool HasOverlays;
        readonly List<ProfileItem> profiles = new List<ProfileItem>();
        readonly List<SettingRow> overrides = new List<SettingRow>();
        readonly Dictionary<Guid, List<SettingRow>> cache = new Dictionary<Guid, List<SettingRow>>();

        public static string Arg(Map args, string key)
        {
            object value;
            return args != null && args.TryGetValue(key, out value) ? value as string ?? "" : "";
        }

        public Inventory(Map args = null)
        {
            Plans = PowerCatalog.BackupTargets(out HasOverlays);
            if (!PowerCatalog.Modern) throw new NotSupportedException("MCP requires modern Windows power APIs.");
            Scheme = Target(Arg(args, "scheme"));
            Rows = Settings(Scheme);
        }

        public SchemeItem Target(string id)
        {
            SchemeItem plan = Plans.Find(p => id == "" ? p.Active : p.Guid == Guid.Parse(id));
            if (plan == null) throw new ArgumentException("Unknown power plan or overlay: " + id);
            return plan;
        }

        public List<SettingRow> Settings(SchemeItem plan)
        {
            List<SettingRow> rows;
            if (!cache.TryGetValue(plan.Guid, out rows)) cache.Add(plan.Guid, rows = PowerCatalog.LoadSettings(plan));
            return rows;
        }

        public List<SettingRow> Overrides()
        {
            if (profiles.Count != 0) return overrides;
            var processor = Rows.FindAll(r => r.Subgroup == ProfileCatalog.Processor);
            foreach (ProfileItem profile in ProfileCatalog.LoadProfiles())
            {
                if (!ProfileCatalog.HasAdjustableTargets(profile)) continue;
                profiles.Add(profile);
                foreach (SchemeItem target in ProfileCatalog.LoadSchemes(profile, Scheme, Plans))
                    foreach (SettingRow row in ProfileCatalog.LoadSettings(profile, target, processor))
                        if (row.HasAc || row.HasDc)
                        {
                            row.ProfileScheme = target.Guid;
                            overrides.Add(row);
                        }
            }
            return overrides;
        }

        public static object SystemInfo(bool writable)
        {
            const string bios = @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS";
            var graphics = new List<string>();
            using (var adapters = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                if (adapters != null)
                    foreach (string sub in adapters.GetSubKeyNames().Where(s => s.Length == 4 && s.All(char.IsDigit)))
                    {
                        string name = Registry.GetValue(adapters.Name + "\\" + sub, "DriverDesc", null) as string;
                        if (name != null) graphics.Add(name);
                    }
            var power = System.Windows.Forms.SystemInformation.PowerStatus;
            return new { writable, manufacturer = Registry.GetValue(bios, "SystemManufacturer", null),
                model = Registry.GetValue(bios, "SystemProductName", null), graphics,
                cpu = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null),
                logicalProcessors = Environment.ProcessorCount, supply = power.PowerLineStatus.ToString(),
                batteryFraction = power.BatteryLifePercent <= 1 ? (float?)power.BatteryLifePercent : null,
                build = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", null) };
        }

        public object Targets()
        {
            var ordinary = PowerCatalog.LoadSchemes();
            Guid active = Guid.Empty;
            bool known = false;
            if (HasOverlays)
                try { known = Native.PowerGetActualOverlayScheme(out active) == Native.Ok; }
                catch (EntryPointNotFoundException) { }
            return Plans.Select(p => {
                bool overlay = !ordinary.Exists(o => o.Guid == p.Guid);
                return new { id = p.Guid, name = p.Name, overlay, active = overlay ? (known ? (bool?)(active == p.Guid) : null) : p.Active };
            }).ToArray();
        }

        public object Groups()
        {
            return Rows.GroupBy(r => r.Subgroup).Select(g => new { id = g.Key, name = g.First().GroupName, count = g.Count() });
        }

        public object Profiles()
        {
            Overrides();
            return profiles.Select(p => new { id = p.Guid, name = p.Name, priority = p.Priority,
                count = overrides.Count(r => r.Profile == p.Guid) });
        }

        static uint? Value(bool exists, uint value) { return exists ? (uint?)value : null; }

        static object Summary(SettingRow r)
        {
            return new { setting = r.Setting, alias = r.Alias, name = r.Name, group = r.GroupName,
                ac = Value(r.HasAc, r.Ac), dc = Value(r.HasDc, r.Dc), unit = r.Units,
                defaultAc = Value(r.HasAcDefault, r.AcDefault), defaultDc = Value(r.HasDcDefault, r.DcDefault),
                hidden = r.AttributesKnown ? (bool?)r.Hidden : null };
        }

        object Override(SettingRow r)
        {
            return new { profile = profiles.First(p => p.Guid == r.Profile).Name, profileId = r.Profile,
                scheme = r.ProfileScheme, setting = r.Setting, alias = r.Alias, name = r.Name,
                ac = Value(r.HasAc, r.Ac), dc = Value(r.HasDc, r.Dc), unit = r.Units };
        }

        public static bool Matches(SettingRow r, string key)
        {
            Guid id;
            return Guid.TryParse(key, out id) ? r.Setting == id :
                key.Length > 0 && r.Alias.Equals(key, StringComparison.OrdinalIgnoreCase);
        }

        static object Page(IEnumerable<SettingRow> rows, Map args, int size)
        {
            var list = rows.ToList();
            int offset = args.ContainsKey("offset") ? (int)args["offset"] : 0;
            int limit = args.ContainsKey("limit") ? (int)args["limit"] : size;
            return new { total = list.Count, offset, nextOffset = offset + limit < list.Count ? (int?)(offset + limit) : null,
                items = list.Skip(offset).Take(limit).Select(Summary).ToArray() };
        }

        public object List(Map args)
        {
            string group = Arg(args, "group"), query = Arg(args, "query");
            return Page(Rows.Where(r => (group == "" || group.Equals(r.Subgroup.ToString(), StringComparison.OrdinalIgnoreCase)
                || group.Equals(r.GroupName, StringComparison.OrdinalIgnoreCase))
                && new[] { r.Name, r.Description, r.Setting.ToString(), r.Alias, r.GroupName }
                    .Any(s => s != null && s.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)), args, 25);
        }

        public object Snapshot(Map args)
        {
            bool first = !args.ContainsKey("offset") || (int)args["offset"] == 0;
            return new { scheme = Scheme.Guid, targets = first ? Targets() : null, daily = Page(Rows, args, 50),
                profiles = first ? Profiles() : null, overrides = first ? Overrides().Select(Override).ToArray() : null };
        }

        public object Detail(Map args)
        {
            SettingRow r = Rows.SingleOrDefault(item => Matches(item, Arg(args, "setting")));
            if (r == null) throw new ArgumentException("Unknown setting");
            return new { scheme = Scheme.Guid, values = Summary(r), subgroup = r.Subgroup, description = r.Description,
                guide = SettingGuide.Hint(r), range = r.HasRange ? new { min = r.Min, max = r.Max, step = r.Increment } : null,
                choices = r.Choices.Select(c => new { value = c.Value, name = c.Name }),
                definition = @"HKEY_LOCAL_MACHINE\" + PowerCatalog.DefinitionPath(r.Subgroup, r.Setting),
                overrides = Overrides().Where(o => o.Setting == r.Setting).Select(Override) };
        }

        public object Scenario(Map args)
        {
            string key = Arg(args, "profile");
            Overrides();
            ProfileItem profile = profiles.SingleOrDefault(p => p.Name.Equals(key, StringComparison.OrdinalIgnoreCase)
                || p.Guid.ToString().Equals(key, StringComparison.OrdinalIgnoreCase));
            if (profile == null) throw new ArgumentException("Unknown profile");
            return overrides.Where(o => o.Profile == profile.Guid).Select(Override);
        }

        public object Differences()
        {
            return Rows.Where(r => (r.HasAc && r.HasAcDefault && r.Ac != r.AcDefault)
                || (r.HasDc && r.HasDcDefault && r.Dc != r.DcDefault)).Select(Summary);
        }

        public object Analyze()
        {
            var findings = new List<object>();
            foreach (bool ac in new[] { true, false })
            {
                var values = Rows.Where(r => ac ? r.HasAc : r.HasDc).Where(r => r.Alias != "")
                    .ToDictionary(r => r.Alias, r => ac ? r.Ac : r.Dc);
                Func<string, uint?> get = key => values.ContainsKey(key) ? (uint?)values[key] : null;
                Action<string, string> note = (alias, reason) => findings.Add(new { side = ac ? "AC" : "DC", alias, value = get(alias), reason });
                if (get("PROCTHROTTLEMIN") > get("PROCTHROTTLEMAX")) note("PROCTHROTTLEMIN", "Minimum exceeds maximum.");
                if (get("PROCTHROTTLEMIN") == 100) note("PROCTHROTTLEMIN", "High performance floor may limit downscaling.");
                if (get("CPMINCORES") == 100) note("CPMINCORES", "Parking disabled. SMT unpark order may have no effect.");
                if (get("LATENCYHINTEPP") > get("PERFEPP") && get("PERFAUTONOMOUS") == 1)
                    note("LATENCYHINTEPP", "Latency hint EPP favors efficiency more than daily EPP. Check platform support.");
                if (get("PERFBOOSTMODE") == 0 && get("PERFBOOSTPOL") > 0)
                    note("PERFBOOSTPOL", "Boost is disabled. Legacy boost preference may be inactive.");
                if (get("PERFAUTONOMOUS") == 1) note("PERFAUTONOMOUS", "Hardware may handle frequency changes independently of OS thresholds.");
            }
            var changed = Overrides().Where(o => o.ProfileScheme == Scheme.Guid).Where(o => Rows.Any(r => r.Setting == o.Setting &&
                ((o.HasAc && r.HasAc && o.Ac != r.Ac) || (o.HasDc && r.HasDc && o.Dc != r.Dc))));
            return new { scheme = Scheme.Guid, findings, differingOverrides = changed.Select(Override).ToArray() };
        }
    }
}
