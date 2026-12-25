// Copyright (C) 2026 Wenbo Zhong
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, version 3 of the License.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace PowerOptionEditor
{
    sealed partial class MainForm
    {
        void InitializeWindow()
        {
            Text = Ui.Title;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Dpi.S(1140), Dpi.S(760));
            MinimumSize = new Size(Dpi.S(860), Dpi.S(560));
        }

        void InitializePageLayout()
        {
            TableLayoutPanel root = _pageContent;
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.Padding = new Padding(Dpi.S(16), Dpi.S(12), Dpi.S(16), Dpi.S(6));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Math.Max(Dpi.S(230), Font.Height * 10 + Dpi.S(70))));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, Math.Max(Dpi.S(24), Font.Height + Dpi.S(8))));
        }

        void InitializeToolbarHost()
        {
            _bar.Dock = DockStyle.Top;
            _bar.AutoSize = false;
            _bar.SizeChanged += delegate { ArrangeBar(); };
            _bar.Margin = new Padding(0, 0, 0, Dpi.S(12));
            _pageContent.Controls.Add(_bar, 0, 0);
        }

        void InitializeTabs()
        {
            _mode.TabPages.Add(Ui.T("daily"));
            _mode.TabPages.Add(Ui.T("scenarios"));
            _mode.Padding = new Point(Dpi.S(12), Dpi.S(5));
            _mode.TabPages.Add(Ui.T("overlay"));
            _mode.Dock = DockStyle.Fill;
            Controls.Add(_mode);
            _mode.TabPages[0].Controls.Add(_pageContent);
            // Only block the scenario page on legacy systems; disabling the
            // container would also disable every daily setting inside it.
            _mode.Selecting += delegate(object sender, TabControlCancelEventArgs e)
            {
                if (_catalogLoading || (e.TabPageIndex > 0 && !PowerCatalog.Modern)) e.Cancel = true;
                else SaveGridPosition();
            };
            _mode.SelectedIndexChanged += delegate { ReloadProfiles(); };
        }

        void InitializeSelectors()
        {
            _profiles.DropDownStyle = _profileSchemes.DropDownStyle = ComboBoxStyle.DropDownList;
            _profiles.Width = Dpi.S(180);
            _profileSchemes.Width = Dpi.S(240);
            _profiles.Visible = _profileSchemes.Visible = false;
            _profiles.SelectedIndexChanged += delegate { ReloadProfileSchemes(); };
            _profileSchemes.SelectedIndexChanged += delegate { ReloadSettings(); };
            _overlays.DropDownStyle = ComboBoxStyle.DropDownList;
            _overlays.Width = Dpi.S(260);
            _overlays.Visible = _differences.Visible = false;
            _overlays.SelectedIndexChanged += delegate { if (OverlayMode) ReloadSettings(); };
            _differences.Text = Ui.T("overlay.filter");
            _differences.AutoSize = true;
            _differences.CheckedChanged += delegate { BindGrid(); };
            AddBar(_overlays);
            AddBar(_differences);
            // Scheme overrides are listed together in the scenario grid.
            // Keep this selector internal so the toolbar only needs the scenario menu.
            Label planCaption = MakeLabel(Ui.T("power.plan"));
            AddBar(planCaption);
            _dailyControls.Add(planCaption);
            _scenarioCaption = MakeLabel(Ui.T("scenarios"));
            _scenarioCaption.Visible = false;
            AddBar(_scenarioCaption);
            _profiles.AccessibleName = Ui.T("scenarios");
            AddBar(_profiles);
            _dailyControls.Add(_schemes);
            _schemes.DropDownStyle = ComboBoxStyle.DropDownList;
            _schemes.Width = Dpi.S(235);
            _schemes.AccessibleName = Ui.T("power.plan");
            _schemes.SelectedIndexChanged += delegate { ReloadSettings(); };
            AddBar(_schemes);
        }

        void InitializeToolbarActions()
        {
            Button refresh = MakeButton(Ui.T("refresh"));
            refresh.Click += delegate { ReloadSchemes(true); };
            AddBar(refresh);

            ContextMenu commands = new ContextMenu();
            MenuItem activate = new MenuItem(Ui.T("set.active"), delegate { OnActivate(); });
            MenuItem export = new MenuItem(Ui.T("export"), delegate { OnExport(); });
            MenuItem import = new MenuItem(Ui.T("import"), delegate { OnImport(); });
            MenuItem unhide = new MenuItem(Ui.T("unhide.all.hidden.options"), delegate { OnUnhideAll(); });
            MenuItem separator = new MenuItem("-");
            commands.MenuItems.AddRange(new[] { activate, export, import, unhide, separator,
                new MenuItem(Ui.T("power.options"), delegate
                {
                    try { Process.Start("control.exe", "powercfg.cpl"); }
                    catch (Exception ex) { Report(ex.Message); }
                }),
                new MenuItem(Ui.T("restart.as.administrator"), delegate { RelaunchAdmin(); }) });
            commands.Popup += delegate
            {
                activate.Visible = export.Visible = import.Visible = unhide.Visible = separator.Visible = !SceneMode && !OverlayMode;
                activate.Enabled = _schemes.SelectedItem != null;
                export.Enabled = import.Enabled = unhide.Enabled = PowerCatalog.Modern;
            };
            Button more = MakeButton(Ui.T("more.actions"));
            more.Click += delegate { commands.Show(more, new Point(0, more.Height)); };
            Disposed += delegate { commands.Dispose(); };
            AddBar(more);
            _dailyControls.Add(_hidden);
            _dailyControls.Add(_defaults);

            Label searchCaption = MakeLabel(Ui.T("search"));
            searchCaption.Dock = DockStyle.Fill;
            searchCaption.Margin = new Padding(0, 0, Dpi.S(8), 0);
            _searchGroup.ColumnCount = 2;
            _searchGroup.RowCount = 1;
            _searchGroup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _searchGroup.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _searchGroup.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _searchGroup.Controls.Add(searchCaption, 0, 0);
            _search.AccessibleName = Ui.T("search");
            _search.Margin = Padding.Empty;
            _search.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _search.TextChanged += delegate { BindGrid(); };
            _searchGroup.Controls.Add(_search, 1, 0);
            AddBar(_searchGroup);
        }

        void InitializeGrid()
        {
            _grid.Dock = DockStyle.Fill;
            _grid.View = View.Details;
            _grid.FullRowSelect = true;
            _grid.GridLines = false;
            _grid.AccessibleName = Ui.T("settings.list");
            _grid.HideSelection = false;
            _grid.MultiSelect = false;
            _grid.ShowItemToolTips = true;
            ImageList spacer = new ImageList();
            spacer.ImageSize = new Size(1, Math.Max(Dpi.S(25), Font.Height + Dpi.S(8)));
            _grid.SmallImageList = spacer;
            AddColumn(Ui.T("group"));
            AddColumn(Ui.T("setting"));
            AddColumn(Ui.T("ac"));
            AddColumn(Ui.T("battery"));
            AddColumn(Ui.T("default.ac"));
            AddColumn(Ui.T("default.battery"));
            AddColumn(Ui.T("hidden"));
            AddColumn(Ui.T("units"));
            _grid.SelectedIndexChanged += delegate { if (!_filling) ShowSelected(); if (_theme.Dark) _grid.Invalidate(); };
            _grid.DoubleClick += delegate { OpenRegistry(true); };
            _grid.ColumnWidthChanged += delegate(object sender, ColumnWidthChangedEventArgs e)
            {
                int[] widths;
                if (!_filling && _columnWidths.TryGetValue(_mode.SelectedIndex, out widths))
                    widths[e.ColumnIndex] = _grid.Columns[e.ColumnIndex].Width;
            };
            _pageContent.Controls.Add(_grid, 0, 1);
        }

        TableLayoutPanel InitializeDetails()
        {
            TableLayoutPanel detail = _inspector;
            detail.Dock = DockStyle.Fill;
            detail.ColumnCount = 1;
            detail.RowCount = 6;
            detail.Margin = new Padding(0, Dpi.S(12), 0, 0);
            detail.Padding = new Padding(Dpi.S(12), Dpi.S(10), Dpi.S(12), Dpi.S(8));
            detail.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            detail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            detail.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            detail.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            detail.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            detail.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _pageContent.Controls.Add(detail, 0, 2);

            Font titleFont = new Font(Font.FontFamily, Font.SizeInPoints + 3, FontStyle.Bold);
            _settingTitle.Font = titleFont;
            Disposed += delegate { titleFont.Dispose(); };
            _settingTitle.Dock = DockStyle.Fill;
            _settingTitle.AutoEllipsis = true;
            _settingTitle.TextAlign = ContentAlignment.MiddleLeft;
            _settingTitle.Height = _settingTitle.Font.Height + Dpi.S(6);
            _settingTitle.Margin = new Padding(0, 0, 0, Dpi.S(4));
            detail.Controls.Add(_settingTitle, 0, 0);

            _description.AccessibleName = Ui.T("setting.description");
            _description.BorderStyle = BorderStyle.None;
            _description.Multiline = true;
            _description.ReadOnly = true;
            _description.ShortcutsEnabled = true;
            _description.HideSelection = false;
            _description.ScrollBars = ScrollBars.Vertical;
            _description.Dock = DockStyle.Fill;
            _description.Margin = new Padding(0, 0, 0, Dpi.S(4));
            detail.Controls.Add(_description, 0, 1);

            _meta.Dock = DockStyle.Fill;
            _meta.Height = Font.Height + Dpi.S(4);
            _meta.AutoEllipsis = true;
            _meta.TextAlign = ContentAlignment.MiddleLeft;
            _meta.Margin = new Padding(0, 0, 0, Dpi.S(4));
            detail.Controls.Add(_meta, 0, 2);
            return detail;
        }

        void InitializeEditors(TableLayoutPanel detail)
        {
            _editorRow.Dock = DockStyle.Top;
            _editorRow.Margin = new Padding(0, Dpi.S(2), 0, Dpi.S(4));
            _editorRow.Resize += delegate { ArrangeEditors(); };
            detail.Controls.Add(_editorRow, 0, 3);
            _acCaption = MakeLabel(Ui.T("ac"));
            _dcCaption = MakeLabel(Ui.T("battery"));
            _acCaption.AutoSize = false;
            _dcCaption.AutoSize = false;
            _acCaption.TextAlign = ContentAlignment.MiddleLeft;
            _dcCaption.TextAlign = ContentAlignment.MiddleLeft;
            _acBox.AccessibleName = _acList.AccessibleName = _acCaption.Text;
            _dcBox.AccessibleName = _dcList.AccessibleName = _dcCaption.Text;
            _acList.DropDownStyle = ComboBoxStyle.DropDownList;
            _dcList.DropDownStyle = ComboBoxStyle.DropDownList;
            _editorRow.Controls.Add(_acCaption);
            _editorRow.Controls.Add(_acList);
            _editorRow.Controls.Add(_acBox);
            _editorRow.Controls.Add(_dcCaption);
            _editorRow.Controls.Add(_dcList);
            _editorRow.Controls.Add(_dcBox);
            _acBox.TextChanged += delegate { UpdatePendingChanges(); };
            _dcBox.TextChanged += delegate { UpdatePendingChanges(); };
            _acList.SelectedIndexChanged += delegate { UpdatePendingChanges(); };
            _dcList.SelectedIndexChanged += delegate { UpdatePendingChanges(); };
            _hidden.CheckedChanged += delegate { UpdatePendingChanges(); };
        }

        void InitializePendingChanges(TableLayoutPanel detail)
        {
            _pending.Dock = DockStyle.Fill;
            _pending.AutoSize = true;
            _pending.MinimumSize = new Size(0, Dpi.S(30));
            _pending.TextAlign = ContentAlignment.MiddleLeft;
            _pending.Padding = new Padding(Dpi.S(4));
            _pending.Margin = new Padding(0, 0, 0, Dpi.S(4));
            detail.Controls.Add(_pending, 0, 4);
        }

        void InitializeActions(TableLayoutPanel detail)
        {
            _actionRow.Dock = DockStyle.Top;
            _actionRow.Margin = new Padding(0, Dpi.S(2), 0, 0);
            _actionRow.Resize += delegate { ArrangeActions(); };
            detail.Controls.Add(_actionRow, 0, 5);
            _hidden.Text = Ui.T("hide.in.power.options");
            _hidden.AutoSize = true;
            _hidden.Margin = Padding.Empty;
            _apply.Text = Ui.T("write.values");
            ConfigureButton(_apply);
            _apply.Click += delegate { OnApply(false); };
            _defaults.Text = Ui.T("restore.defaults");
            ConfigureButton(_defaults);
            _defaults.Click += delegate { OnApply(true); };
            Button copy = MakeButton(Ui.T("copy.guid"));
            copy.Click += delegate { CopyGuid(); };
            Button reg = MakeButton(Ui.T("open.registry"));
            reg.Click += delegate { OpenRegistry(); };
            _actionRow.Controls.Add(_hidden);
            _actionRow.Controls.Add(_defaults);
            _resetAc = MakeButton(Ui.T("overlay.resetac"));
            _resetDc = MakeButton(Ui.T("overlay.resetdc"));
            _resetAc.Visible = _resetDc.Visible = false;
            _resetAc.Click += delegate { ResetOverlay(true); };
            _resetDc.Click += delegate { ResetOverlay(false); };
            _actionRow.Controls.Add(_resetAc);
            _actionRow.Controls.Add(_resetDc);
            _actionRow.Controls.Add(copy);
            _actionRow.Controls.Add(reg);
            _actionRow.Controls.Add(_apply);
            Button details = MakeButton(Ui.T("copy.details"));
            details.Click += delegate {
                SettingRow row = SelectedRow();
                if (row == null) return;
                try
                {
                    string source = OverlayMode ? _overlays.Text : SceneMode ? _profiles.Text + " / " + row.ProfileScheme : _schemes.Text;
                    Clipboard.SetText(SettingGuide.Details(row, source));
                    Report(Ui.T("details.copied"));
                }
                catch (Exception ex) { Report(ex.Message); }
            };
            _actionRow.Controls.Add(details);
        }

        void InitializeStatus()
        {
            _status.Dock = DockStyle.Fill;
            _status.AutoEllipsis = true;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _pageContent.Controls.Add(_status, 0, 3);
        }

        void InitializeWindowEvents()
        {
            KeyPreview = true;
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Control && e.KeyCode == Keys.F)
                {
                    _search.Focus();
                    _search.SelectAll();
                    e.Handled = true;
                }
            };

            Load += delegate
            {
                RefreshTheme();
                ArrangeBar();
                ArrangeEditors();
                ArrangeActions();
                Report(Ui.T("loading.power.plans"));
            };
            Shown += delegate { ReloadSchemes(false); };
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            QueueLayoutRepair();
        }

        void QueueLayoutRepair()
        {
            if (_layoutQueued || !IsHandleCreated || IsDisposed || WindowState == FormWindowState.Minimized) return;
            _layoutQueued = true;
            BeginInvoke((MethodInvoker)delegate
            {
                _layoutQueued = false;
                if (IsDisposed || WindowState == FormWindowState.Minimized) return;
                _pageContent.SuspendLayout();
                ArrangeBar();
                ArrangeEditors();
                ArrangeActions();
                _pageContent.ResumeLayout(true);
                _pageContent.PerformLayout();
                _grid.Invalidate();
            });
        }

        void RefreshTheme()
        {
            if (!_theme.Apply(this)) return;
            foreach (ListViewItem item in _grid.Items)
                _theme.MarkDefaults(item, (SettingRow)item.Tag);
            _inspector.BackColor = _editorRow.BackColor = _actionRow.BackColor
                = _settingTitle.BackColor = _description.BackColor = _meta.BackColor
                = _acCaption.BackColor = _dcCaption.BackColor = _theme.Detail;
            _meta.ForeColor = _status.ForeColor = _description.ForeColor = _theme.SecondaryText;
            UpdatePendingChanges();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _theme.ApplyTitleBar(Handle);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // Theme, preference and high-contrast broadcasts can arrive in a burst.
            if ((m.Msg == 0x001A || m.Msg == 0x031A || m.Msg == 0x0015)
                && IsHandleCreated && !IsDisposed && !_themeUpdateQueued)
            {
                _themeUpdateQueued = true;
                BeginInvoke((MethodInvoker)delegate
                {
                    _themeUpdateQueued = false;
                    if (!IsDisposed) RefreshTheme();
                });
            }
        }

        Label MakeLabel(string text)
        {
            Label label = new Label();
            label.Text = text;
            label.AutoSize = true;
            label.Margin = Padding.Empty;
            label.TextAlign = ContentAlignment.MiddleLeft;
            return label;
        }

        Button MakeButton(string text)
        {
            Button button = new ThemedButton();
            button.Text = text;
            ConfigureButton(button);
            return button;
        }

        void ConfigureButton(Button button)
        {
            button.AutoSize = true;
            button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            button.MinimumSize = new Size(Dpi.S(64), Math.Max(Dpi.S(30), Font.Height + Dpi.S(10)));
            button.Padding = new Padding(Dpi.S(8), 0, Dpi.S(8), 0);
            button.Margin = Padding.Empty;
        }

        void AddBar(Control control)
        {
            control.Margin = Padding.Empty;
            _bar.Controls.Add(control);
        }

        void ArrangeBar()
        {
            if (_arrangingBar || WindowState == FormWindowState.Minimized || _bar.ClientSize.Width < Dpi.S(200)) return;
            _arrangingBar = true;
            int gap = Dpi.S(8);
            int width = _bar.ClientSize.Width;
            int rowHeight = Math.Max(Dpi.S(30), Font.Height + Dpi.S(10));
            foreach (Control control in _bar.Controls)
                if (control.Visible && control != _searchGroup) rowHeight = Math.Max(rowHeight, control.Height);

            int x = 0;
            int y = 0;
            foreach (Control control in _bar.Controls)
            {
                if (!control.Visible || control == _searchGroup) continue;
                if (x > 0 && x + control.Width > width) { x = 0; y += rowHeight + gap; }
                control.Location = new Point(x, y + (rowHeight - control.Height) / 2);
                x += control.Width + gap;
            }

            int searchWidth = Math.Min(width, Dpi.S(250));
            if (x + searchWidth > width) y += rowHeight + gap;
            _searchGroup.SetBounds(width - searchWidth, y, searchWidth, rowHeight);
            _bar.Height = y + rowHeight;
            _arrangingBar = false;
        }

        void ArrangeEditors()
        {
            if (_arrangingEditors || _acCaption == null || WindowState == FormWindowState.Minimized || _editorRow.ClientSize.Width < Dpi.S(200)) return;
            _arrangingEditors = true;
            int gap = Dpi.S(16);
            int width = _editorRow.ClientSize.Width;
            int acWidth = (width - gap) / 2;
            int dcLeft = acWidth + gap;
            int labelHeight = Font.Height + Dpi.S(4);
            int editHeight = Math.Max(_acList.Height, _acBox.Height);
            _acCaption.SetBounds(0, 0, acWidth, labelHeight);
            _dcCaption.SetBounds(dcLeft, 0, width - dcLeft, labelHeight);
            _acList.SetBounds(0, labelHeight, acWidth, editHeight);
            _acBox.SetBounds(0, labelHeight, acWidth, editHeight);
            _dcList.SetBounds(dcLeft, labelHeight, width - dcLeft, editHeight);
            _dcBox.SetBounds(dcLeft, labelHeight, width - dcLeft, editHeight);
            _editorRow.Height = labelHeight + editHeight;
            _arrangingEditors = false;
        }

        void ArrangeActions()
        {
            if (_arrangingActions || WindowState == FormWindowState.Minimized) return;
            _arrangingActions = true;
            int gap = Dpi.S(8);
            int x = 0;
            int y = 0;
            int width = _actionRow.ClientSize.Width;
            int rowHeight = Math.Max(Dpi.S(30), _apply.Height);
            foreach (Control control in _actionRow.Controls)
                if (control.Visible) rowHeight = Math.Max(rowHeight, control.Height);
            foreach (Control control in _actionRow.Controls)
            {
                if (!control.Visible || control == _apply) continue;
                if (x > 0 && x + control.Width > width) { x = 0; y += rowHeight + gap; }
                control.Location = new Point(x, y + (rowHeight - control.Height) / 2);
                x += control.Width + gap;
            }
            if (x + _apply.Width > width) y += rowHeight + gap;
            _apply.Location = new Point(Math.Max(0, width - _apply.Width), y + (rowHeight - _apply.Height) / 2);
            _actionRow.Height = y + rowHeight;
            _arrangingActions = false;
        }

        void AddColumn(string text)
        {
            ColumnHeader header = new ColumnHeader();
            header.Text = text;
            header.Width = Dpi.S(80);
            _grid.Columns.Add(header);
        }

        void FitColumns(ListViewItem[] items)
        {
            int page = _mode.SelectedIndex;
            int[] cached;
            if (_columnWidths.TryGetValue(page, out cached))
            {
                for (int c = 0; c < cached.Length; c++)
                    if (_grid.Columns[c].Width != cached[c]) _grid.Columns[c].Width = cached[c];
                return;
            }
            int[] widths = new int[_grid.Columns.Count];
            int pad = Dpi.S(18);
            for (int c = 0; c < _grid.Columns.Count; c++)
            {
                if (SceneMode && c >= 4 && c <= 6) { _grid.Columns[c].Width = 0; continue; }
                int width = TextRenderer.MeasureText(_grid.Columns[c].Text, _grid.Font).Width + pad;
                HashSet<string> measured = new HashSet<string>(StringComparer.Ordinal);
                measured.Add(_grid.Columns[c].Text);
                foreach (ListViewItem item in items)
                {
                    string text = item.SubItems[c].Text;
                    if (!measured.Add(text)) continue;
                    int itemWidth = TextRenderer.MeasureText(text, _grid.Font).Width + pad;
                    if (itemWidth > width) width = itemWidth;
                }
                _grid.Columns[c].Width = width;
                widths[c] = width;
            }
            if (items.Length > 0) _columnWidths[page] = widths;
        }

    }
}
