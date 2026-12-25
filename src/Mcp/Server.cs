using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace PowerOptionEditor
{
    static class Server
    {
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 8388608, RecursionLimit = 48 };
        static readonly Dictionary<string, Func<Map, object>> Calls = new Dictionary<string, Func<Map, object>>();
        static readonly List<object> Tools = new List<object>();
        static bool initialized;

        public static string Encode(object value) { return Json.Serialize(value); }

        static void Tool(string name, string description, Func<Map, object> call, string keys = "", bool write = false)
        {
            var properties = new Map();
            var required = new List<string>();
            foreach (string field in keys.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string key = field.TrimEnd('!');
                if (field != key) required.Add(key);
                if (key == "offset" || key == "limit")
                    properties[key] = new { type = "integer", minimum = key == "limit" ? 1 : 0, maximum = key == "limit" ? 100 : int.MaxValue };
                else if (key == "changes")
                    properties[key] = new { type = "array", minItems = 1, maxItems = 100, items = new {
                        type = "object", additionalProperties = false, required = new[] { "setting" },
                        properties = new {
                            setting = new { type = "string", description = "Setting GUID or powercfg alias" },
                            scheme = new { type = "string", description = "Plan or overlay GUID; defaults to active plan" },
                            profile = new { type = "string", description = "Existing scenario GUID" },
                            ac = new { type = "integer", minimum = 0 }, dc = new { type = "integer", minimum = 0 },
                            hidden = new { type = "boolean", description = "Global setting visibility, daily only" },
                            defaults = new { type = "boolean", description = "Restore available daily defaults" }
                        } } };
                else properties[key] = new { type = "string", minLength = 1 };
            }
            Tools.Add(new { name, description, inputSchema = new { type = "object", properties, required, additionalProperties = false },
                annotations = new { readOnlyHint = !write, destructiveHint = write, openWorldHint = false } });
            Calls.Add(name, args => {
                if (required.Any(k => !args.ContainsKey(k)) || args.Keys.Any(k => !properties.ContainsKey(k)))
                    throw new ArgumentException("Missing or unknown argument for " + name);
                foreach (var pair in args)
                {
                    if (pair.Key == "changes") continue;
                    if (pair.Key == "offset" || pair.Key == "limit")
                    {
                        if (!(pair.Value is int) || (int)pair.Value < (pair.Key == "limit" ? 1 : 0)
                            || (pair.Key == "limit" && (int)pair.Value > 100)) throw new ArgumentException(pair.Key);
                    }
                    else if (string.IsNullOrWhiteSpace(pair.Value as string)) throw new ArgumentException(pair.Key);
                }
                return call(args);
            });
        }

        static void Register(bool writable)
        {
            Tool("get_system_info", "Local hardware, battery, OS and write mode.", a => Inventory.SystemInfo(writable));
            Tool("list_power_schemes", "Plans and power mode overlays with identifiers and active state.", a => new Inventory().Targets());
            Tool("list_power_groups", "All groups and setting counts.", a => new Inventory().Groups());
            Tool("list_profiles", "Scenarios with existing override values, priorities and counts.", a => new Inventory().Profiles());
            Tool("get_power_snapshot", "Compact daily values including hidden entries plus all scenario overrides. AC is plugged in, DC is battery. Optional scheme GUID selects a plan or overlay. Use offset/limit for daily pages.", a => new Inventory(a).Snapshot(a), "scheme offset limit");
            Tool("list_power_settings", "Page through settings with aliases, GUIDs, AC/DC and defaults. Filter by group GUID or name and query.", a => new Inventory(a).List(a), "scheme group query offset limit");
            Tool("search_power_settings", "Search name, description, GUID or alias.", a => new Inventory(a).List(a), "scheme query! offset limit");
            Tool("get_power_setting", "Full setting details and matching scenario overrides by alias or GUID.", a => new Inventory(a).Detail(a), "scheme setting!");
            Tool("get_profile_settings", "All existing overrides for a profile GUID or localized name, across targets. Null means absent.", a => new Inventory().Scenario(a), "profile!");
            Tool("compare_power_settings", "Daily values differing from known scheme defaults.", a => new Inventory(a).Differences(), "scheme");
            Tool("analyze_power_policy", "Review policy interactions and scenario overrides. Findings are configuration clues, not measured hardware behavior.", a => new Inventory(a).Analyze(), "scheme");
            Tool("preview_power_changes", "Validate a batch and show old/new values. No power settings are changed. An apply token is available only in write mode.", a => Changes.Preview(a, writable), "changes!");
            Tool("export_power_settings", "Return GUI-compatible backup XML in pages. Pass the returned snapshot ID and offset for subsequent pages.", a => Changes.Export(a), "snapshot offset");
            Tool("preview_power_import", "Preview a GUI XML backup supplied as text. Unknown targets are skipped. Does not apply changes.", a => Changes.Import((string)a["xml"], writable), "xml!");
            if (writable)
            {
                Tool("apply_power_changes", "Commit exactly the last preview after user review. Single-use token expires after five minutes.", a => Changes.Apply((string)a["token"]), "token!", true);
                Tool("preview_power_rollback", "Preview restoring the most recent batch from this session. Apply with its token.", a => Changes.Rollback());
            }
        }

        static object Error(object id, int code, string message)
        {
            return new { jsonrpc = "2.0", id, error = new { code, message } };
        }

        static object Respond(string line, bool writable)
        {
            Map request;
            try { request = Json.DeserializeObject(line) as Map; }
            catch (Exception) { return Error(null, -32700, "Parse error"); }
            if (request == null || !request.ContainsKey("method") || !request.ContainsKey("jsonrpc")
                || request["jsonrpc"] as string != "2.0" || !(request["method"] is string))
                return Error(null, -32600, "Invalid request");
            if (!request.ContainsKey("id")) return null;
            object id = request["id"];
            string method = (string)request["method"];
            Map param = request.ContainsKey("params") ? request["params"] as Map : new Map();
            if (param == null) return Error(id, -32602, "Invalid parameters");
            object result;
            if (method == "initialize")
            {
                string version = Inventory.Arg(param, "protocolVersion");
                if (!new[] { "2024-11-05", "2025-03-26", "2025-06-18", "2025-11-25" }.Contains(version)) version = "2025-11-25";
                initialized = true;
                result = new { protocolVersion = version, capabilities = new { tools = new { listChanged = false } },
                    serverInfo = new { name = "power-option-editor", version = "1.0.0" },
                    instructions = "Start with get_power_snapshot and analyze_power_policy. Follow daily.nextOffset until null for a full audit. Check each overlay separately using scheme. Review preview before applying. Write mode: " + writable };
            }
            else if (method == "ping") result = new Map();
            else if (!initialized) return Error(id, -32002, "Initialize first");
            else if (method == "tools/list") result = new { tools = Tools };
            else if (method == "tools/call")
            {
                Func<Map, object> call;
                Map args = param.ContainsKey("arguments") ? param["arguments"] as Map : new Map();
                if (args == null || !Calls.TryGetValue(Inventory.Arg(param, "name"), out call))
                    return Error(id, -32602, "Unknown or unavailable tool, or invalid arguments");
                try { result = new { content = new[] { new { type = "text", text = Encode(call(args)) } }, isError = false }; }
                catch (Exception ex) { result = new { content = new[] { new { type = "text", text = ex.Message } }, isError = true }; }
            }
            else return Error(id, -32601, "Method not found");
            return new { jsonrpc = "2.0", id, result };
        }

        static void Main(string[] args)
        {
            bool writable = args.Length == 1 && args[0] == "--allow-write";
            Register(writable);
            using (var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
            using (var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true })
            {
                string line;
                while ((line = input.ReadLine()) != null)
                {
                    try
                    {
                        object response = Respond(line, writable);
                        if (response != null) output.WriteLine(Encode(response));
                    }
                    catch (Exception) { output.WriteLine(Encode(Error(null, -32603, "Could not serialize response"))); }
                }
            }
        }
    }
}
