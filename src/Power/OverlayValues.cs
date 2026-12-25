// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.ComponentModel;
using Microsoft.Win32;

namespace PowerOptionEditor
{
    sealed class OverlayValues
    {
        static readonly Guid Graphics = new Guid("5fb4938d-1ee8-4b0f-9a3c-5036b0ab995c");
        static readonly Guid AmdSlider = new Guid("c763b4ec-0e50-4b6b-9bed-2b92a6ee884e");
        static readonly Guid AmdOverlay = new Guid("7ec1751b-60ed-4588-afb5-9819d3d77d90");
        bool IsAmdSlider { get { return Base.Subgroup == AmdSlider && Base.Setting == AmdOverlay; } }
        public SchemeItem Mode;
        public SettingRow Base;
        public bool Editable
        {
            get { return Base.Subgroup == ProfileCatalog.Processor || Base.Subgroup == Graphics || IsAmdSlider; }
        }
        public uint? Ac, Dc;
        uint? presetAc, presetDc;
        string path, presetPath;

        Guid baseScheme;

        public string BaseRegistryPath
        {
            get
            {
                string valuePath = PowerCatalog.SchemeValuePath(baseScheme, Base.Subgroup, Base.Setting);
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(valuePath))
                    if (key != null) return valuePath;
                return PowerCatalog.SchemeDefaultPath(baseScheme, Base.Subgroup, Base.Setting);
            }
        }

        public string RegistryPath
        {
            get
            {
                if (Ac.HasValue || Dc.HasValue) return path;
                if (presetAc.HasValue || presetDc.HasValue) return presetPath;
                return PowerCatalog.DefinitionPath(Base.Subgroup, Base.Setting);
            }
        }

        public string Sources
        {
            get { return Source(Ac, presetAc, Base.HasAc) + " / " + Source(Dc, presetDc, Base.HasDc); }
        }

        static string Source(uint? custom, uint? preset, bool available)
        {
            return custom.HasValue ? Ui.T("overlay.custom") : preset.HasValue ? Ui.T("overlay.preset")
                : available ? Ui.T("overlay.inherit") : "—";
        }

        static uint? Read(RegistryKey key, string name)
        {
            object value = key == null ? null : key.GetValue(name);
            return value is int ? unchecked((uint)(int)value) : (uint?)null;
        }

        public static List<SettingRow> Load(SchemeItem mode, SchemeItem plan)
        {
            List<SettingRow> rows = new List<SettingRow>();
            foreach (SettingRow b in PowerCatalog.LoadSettings(plan))
            {
                OverlayValues v = new OverlayValues { Base = b, Mode = mode, baseScheme = plan.Guid };
                v.path = PowerCatalog.SchemeValuePath(mode.Guid, b.Subgroup, b.Setting);
                v.presetPath = PowerCatalog.SchemeDefaultPath(mode.Guid, b.Subgroup, b.Setting);
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(v.path))
                {
                    v.Ac = Read(key, "ACSettingIndex");
                    v.Dc = Read(key, "DCSettingIndex");
                }
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(v.presetPath))
                {
                    v.presetAc = Read(key, "ACSettingIndex") ?? Read(key, "ProvAcSettingIndex");
                    v.presetDc = Read(key, "DCSettingIndex") ?? Read(key, "ProvDcSettingIndex");
                }
                uint? ac = v.Ac ?? v.presetAc, dc = v.Dc ?? v.presetDc;
                if (!v.Editable && !ac.HasValue && !dc.HasValue) continue;
                SettingRow row = b.CopyForProfile();
                row.Overlay = v;
                row.HasAc |= ac.HasValue;
                row.HasDc |= dc.HasValue;
                row.Ac = ac ?? b.Ac;
                row.Dc = dc ?? b.Dc;
                row.HasAcDefault = v.presetAc.HasValue || b.HasAc;
                row.HasDcDefault = v.presetDc.HasValue || b.HasDc;
                row.AcDefault = v.presetAc ?? b.Ac;
                row.DcDefault = v.presetDc ?? b.Dc;
                if (row.HasAc || row.HasDc) rows.Add(row);
            }
            return rows;
        }

        public bool Differs(SettingRow row)
        {
            return row.HasAc != Base.HasAc || row.HasDc != Base.HasDc ||
                row.Ac != Base.Ac || row.Dc != Base.Dc;
        }

        void Change(bool ac, uint? previous, uint? next)
        {
            if (previous == next) return;
            string name = ac ? "ACSettingIndex" : "DCSettingIndex";
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(path))
                if (Read(key, name) != previous) throw new InvalidOperationException(Ui.T("overlay.stale"));
            if (IsAmdSlider && next.HasValue)
            {
                // Vendor setting: only change the selected mode's user override, never its preset.
                using (RegistryKey key = Registry.LocalMachine.CreateSubKey(path))
                {
                    if (Read(key, name) != previous || (previous == null && key.GetValue(name) != null))
                        throw new InvalidOperationException(Ui.T("overlay.stale"));
                    key.SetValue(name, unchecked((int)next.Value), RegistryValueKind.DWord);
                    uint actual;
                    if (!PowerCatalog.TryReadIndex(Mode, Base, ac, out actual) || actual != next.Value)
                    {
                        if (Read(key, name) == next)
                        {
                            if (previous.HasValue) key.SetValue(name, unchecked((int)previous.Value), RegistryValueKind.DWord);
                            else key.DeleteValue(name);
                        }
                        throw new InvalidOperationException(Ui.T("overlay.stale"));
                    }
                }
            }
            else if (next.HasValue)
            {
                uint rc = PowerCatalog.WriteIndex(Mode, Base, ac, next.Value);
                if (rc != Native.Ok) throw new Win32Exception((int)rc);
            }
            else
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(path, true))
                {
                    if (key == null || Read(key, name) != previous)
                        throw new InvalidOperationException(Ui.T("overlay.stale"));
                    key.DeleteValue(name);
                }
            }
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(path))
                if (Read(key, name) != next) throw new InvalidOperationException(Ui.T("overlay.stale"));
        }

        public void Save(uint? ac, uint? dc)
        {
            if (!Editable || Mode.Guid == Guid.Empty || Base.Profile != Guid.Empty || Base.Legacy)
                throw new InvalidOperationException(Ui.T("overlay.readonly"));
            if (IsAmdSlider && ((ac != Ac && ac > 3) || (dc != Dc && dc > 3)))
                throw new ArgumentOutOfRangeException(null, Ui.T("value.is.outside.the.range.or.does.not.match.the.increment"));
            Change(true, Ac, ac);
            try { Change(false, Dc, dc); }
            catch
            {
                Change(true, ac, Ac);
                throw;
            }
            Guid id = Mode.Guid;
            if (PowerCatalog.ActiveOverlay() == id)
            {
                uint rc = Native.PowerSetActiveOverlayScheme(ref id);
                if (rc != Native.Ok) throw new Win32Exception((int)rc);
            }
        }
    }
}
