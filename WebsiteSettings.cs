using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

internal sealed class WebsiteSettings : Form
{
    private readonly ListBox groupList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly ListView siteList = new ListView {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true,
        MultiSelect = false, HideSelection = false
    };
    private readonly Button renameGroup = MakeButton("重命名");
    private readonly Button deleteGroup = MakeButton("删除");
    private readonly Button upGroup = MakeButton("上移");
    private readonly Button downGroup = MakeButton("下移");
    private readonly Button addSite = MakeButton("新增网址");
    private readonly Button batchSites = MakeButton("批量添加");
    private readonly Button editSite = MakeButton("编辑");
    private readonly Button removeSite = MakeButton("删除");
    private readonly Button moveSite = MakeButton("移到分组");
    private readonly ContextMenuStrip moveMenu = new ContextMenuStrip();
    private readonly Button upSite = MakeButton("上移");
    private readonly Button downSite = MakeButton("下移");
    private readonly Action<List<SiteGroup>> save;
    internal readonly List<SiteGroup> Groups;

    internal WebsiteSettings(List<SiteGroup> groups, Guid? active, Action<List<SiteGroup>> save)
    {
        this.save = save;
        Groups = groups.Select(group => new SiteGroup(group.Id, group.Name, group.Sites)).ToList();

        Text = "网址设置";
        ClientSize = new Size(900, 495);
        MinimumSize = new Size(840, 400);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;

        var layout = new TableLayoutPanel {
            Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 4
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 229));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        siteList.Columns.Add("网站名称", 175);
        siteList.Columns.Add("网址", 375);
        siteList.Resize += (sender, e) =>
        {
            siteList.Columns[1].Width = Math.Max(140, siteList.ClientSize.Width - siteList.Columns[0].Width - 20);
        };
        siteList.DoubleClick += (sender, e) => EditSite(false);
        siteList.SelectedIndexChanged += (sender, e) => UpdateActions();
        groupList.SelectedIndexChanged += (sender, e) => RefreshSites(null);
        var newGroup = MakeButton("新建分组");
        newGroup.Click += (sender, e) => EditGroup(true);
        renameGroup.Click += (sender, e) => EditGroup(false);
        deleteGroup.Click += (sender, e) => DeleteGroup();
        upGroup.Click += (sender, e) => ReorderGroup(-1);
        downGroup.Click += (sender, e) => ReorderGroup(1);
        addSite.Click += (sender, e) => EditSite(true);
        batchSites.Click += (sender, e) => AddBatch();
        editSite.Click += (sender, e) => EditSite(false);
        removeSite.Click += (sender, e) => RemoveSite();
        moveSite.Click += (sender, e) => ShowMoveMenu();
        upSite.Click += (sender, e) => ReorderSite(-1);
        downSite.Click += (sender, e) => ReorderSite(1);

        layout.Controls.Add(MakeLabel("分组"), 0, 0);
        layout.Controls.Add(MakeLabel("组内网站"), 1, 0);
        layout.Controls.Add(groupList, 0, 1);
        layout.Controls.Add(siteList, 1, 1);
        layout.Controls.Add(Buttons(newGroup, renameGroup, deleteGroup, upGroup, downGroup), 0, 2);
        layout.Controls.Add(Buttons(addSite, batchSites, editSite, removeSite, moveSite, upSite, downSite), 1, 2);

        var saveButton = MakeButton("保存");
        saveButton.Click += (sender, e) => SaveSettings();
        var cancel = MakeButton("取消");
        cancel.DialogResult = DialogResult.Cancel;
        CancelButton = cancel;
        var footer = Buttons(saveButton, cancel);
        footer.FlowDirection = FlowDirection.RightToLeft;
        footer.Margin = new Padding(0, 12, 0, 0);
        layout.Controls.Add(footer, 0, 3);
        layout.SetColumnSpan(footer, 2);
        Controls.Add(layout);
        RefreshGroups(active);
    }

    private SiteGroup CurrentGroup { get { return groupList.SelectedItem as SiteGroup; } }

    private SiteEntry CurrentSite
    {
        get { return siteList.SelectedItems.Count == 0 ? null : (SiteEntry)siteList.SelectedItems[0].Tag; }
    }

    private static Button MakeButton(string title)
    {
        return new Button { Text = title, AutoSize = true, MinimumSize = new Size(51, 25) };
    }

    private static Label MakeLabel(string text)
    {
        return new Label { Text = text, AutoSize = true, Margin = new Padding(3, 0, 3, 6) };
    }

    private static FlowLayoutPanel Buttons(params Button[] buttons)
    {
        var flow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        flow.Controls.AddRange(buttons);
        return flow;
    }

    private void RefreshGroups(Guid? active)
    {
        groupList.BeginUpdate();
        try
        {
            groupList.Items.Clear();
            groupList.Items.AddRange(Groups.ToArray());
            var group = Groups.FirstOrDefault(item => item.Id == active) ?? Groups.FirstOrDefault();
            if (group != null) groupList.SelectedItem = group;
        }
        finally
        {
            groupList.EndUpdate();
        }
        RefreshSites(null);
    }

    private void RefreshSites(Guid? active)
    {
        siteList.BeginUpdate();
        try
        {
            siteList.Items.Clear();
            if (CurrentGroup != null)
            {
                foreach (SiteEntry site in CurrentGroup.Sites)
                {
                    var item = new ListViewItem(site.Name.Length == 0 ? site.Address.Authority : site.Name);
                    item.SubItems.Add(site.Address.AbsoluteUri);
                    item.Tag = site;
                    siteList.Items.Add(item);
                    if (site.Id == active)
                    {
                        item.Selected = true;
                        item.Focused = true;
                    }
                }
            }
        }
        finally
        {
            siteList.EndUpdate();
        }
        UpdateActions();
    }

    private void UpdateActions()
    {
        var group = CurrentGroup;
        int groupIndex = groupList.SelectedIndex;
        int siteIndex = siteList.SelectedIndices.Count == 0 ? -1 : siteList.SelectedIndices[0];
        bool hasSite = siteIndex >= 0;
        renameGroup.Enabled = deleteGroup.Enabled = addSite.Enabled = batchSites.Enabled = group != null;
        upGroup.Enabled = groupIndex > 0;
        downGroup.Enabled = groupIndex >= 0 && groupIndex + 1 < Groups.Count;
        editSite.Enabled = removeSite.Enabled = hasSite;
        moveSite.Enabled = hasSite && Groups.Count > 1;
        upSite.Enabled = siteIndex > 0;
        downSite.Enabled = group != null && hasSite && siteIndex + 1 < group.Sites.Count;
    }

    private void EditGroup(bool adding)
    {
        var group = adding ? null : CurrentGroup;
        if (!adding && group == null) return;
        ShowEditor(adding ? "新建分组" : "重命名分组",
            new[] { "分组名称" }, new[] { adding ? "" : group.Name }, false, values =>
            {
                string name = values[0].Trim();
                if (name.Length == 0) throw new FormatException("请填写分组名称。");
                if (Groups.Any(item => item != group && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                    throw new FormatException("已有同名分组。");
                if (adding)
                {
                    group = new SiteGroup(name);
                    Groups.Add(group);
                }
                else group.Name = name;
                RefreshGroups(group.Id);
            });
    }

    private void DeleteGroup()
    {
        var group = CurrentGroup;
        int index = groupList.SelectedIndex;
        if (group == null) return;
        if (group.Sites.Count > 0 &&
            MessageBox.Show(this, "删除「" + group.Name + "」及其中的 " + group.Sites.Count + " 个网址？",
                "删除分组", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        Groups.RemoveAt(index);
        var selection = Groups.Count == 0 ? (Guid?)null : Groups[Math.Min(index, Groups.Count - 1)].Id;
        RefreshGroups(selection);
    }

    private void ReorderGroup(int offset)
    {
        var group = CurrentGroup;
        int index = groupList.SelectedIndex;
        Groups.RemoveAt(index);
        Groups.Insert(index + offset, group);
        RefreshGroups(group.Id);
    }

    private void EditSite(bool adding)
    {
        var group = CurrentGroup;
        var existing = adding ? null : CurrentSite;
        if (group == null || (!adding && existing == null)) return;
        ShowEditor(adding ? "新增网址" : "编辑网址",
            new[] { "网站名称（可选）", "网址" },
            existing == null ? new[] { "", "" } : new[] { existing.Name, existing.Address.AbsoluteUri },
            false, values =>
            {
                Uri address = WebsiteCatalog.ParseAddress(values[1]);
                if (group.Sites.Any(site => site != existing && site.Address.AbsoluteUri == address.AbsoluteUri))
                    throw new FormatException("这个分组已经有该网址。");
                var updated = new SiteEntry(existing == null ? Guid.NewGuid() : existing.Id, values[0].Trim(), address);
                if (existing == null) group.Sites.Add(updated);
                else group.Sites[group.Sites.IndexOf(existing)] = updated;
                RefreshSites(updated.Id);
            });
    }

    private void AddBatch()
    {
        var group = CurrentGroup;
        if (group == null) return;
        ShowEditor("批量添加网址", new[] { "每行填写一个网址" }, new[] { "" }, true, values =>
        {
            var addresses = WebsiteCatalog.ParseLines(values[0].Split('\n')).ToArray();
            if (addresses.Length == 0) throw new FormatException("请至少填写一个网址。");
            var seen = new HashSet<string>(group.Sites.Select(site => site.Address.AbsoluteUri), StringComparer.Ordinal);
            foreach (Uri address in addresses.Where(address => seen.Add(address.AbsoluteUri)))
            {
                group.Sites.Add(new SiteEntry(Guid.NewGuid(), "", address));
            }
            RefreshSites(null);
        });
    }

    private void RemoveSite()
    {
        var group = CurrentGroup;
        var site = CurrentSite;
        if (group == null || site == null) return;
        int index = group.Sites.IndexOf(site);
        group.Sites.RemoveAt(index);
        Guid? next = group.Sites.Count == 0 ? (Guid?)null : group.Sites[Math.Min(index, group.Sites.Count - 1)].Id;
        RefreshSites(next);
    }

    private void ReorderSite(int offset)
    {
        var group = CurrentGroup;
        var site = CurrentSite;
        int index = group.Sites.IndexOf(site);
        group.Sites.RemoveAt(index);
        group.Sites.Insert(index + offset, site);
        RefreshSites(site.Id);
    }

    private void ShowMoveMenu()
    {
        var source = CurrentGroup;
        var site = CurrentSite;
        if (source == null || site == null) return;
        moveMenu.Items.Clear();
        foreach (SiteGroup group in Groups.Where(item => item != source))
        {
            var destination = group;
            var item = moveMenu.Items.Add(destination.Name, null, (sender, e) =>
            {
                source.Sites.Remove(site);
                destination.Sites.Add(site);
                groupList.SelectedItem = destination;
                RefreshSites(site.Id);
            });
            item.Enabled = destination.Sites.All(entry => entry.Address.AbsoluteUri != site.Address.AbsoluteUri);
        }

        moveMenu.Show(moveSite, new Point(0, moveSite.Height));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) moveMenu.Dispose();
        base.Dispose(disposing);
    }

    private void SaveSettings()
    {
        try
        {
            save(Groups);
            DialogResult = DialogResult.OK;
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "保存网址失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ShowEditor(string title, string[] labels, string[] values, bool multiline, Action<string[]> commit)
    {
        using (var dialog = new Form {
            Text = title, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
            ClientSize = new Size(490, multiline ? 310 : 86 + 52 * labels.Length), FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false, AutoScaleMode = AutoScaleMode.Dpi, Font = Font
        })
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(14) };
            var inputs = new List<TextBox>();
            for (int index = 0; index < labels.Length; index++)
            {
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.Controls.Add(MakeLabel(labels[index]));
                var input = new TextBox { Dock = DockStyle.Fill, Text = values[index], Multiline = multiline };
                input.Margin = new Padding(3, 0, 3, 10);
                if (multiline)
                {
                    input.AcceptsReturn = true;
                    input.WordWrap = false;
                    input.ScrollBars = ScrollBars.Both;
                }
                layout.RowStyles.Add(new RowStyle(multiline ? SizeType.Percent : SizeType.AutoSize, 100));
                layout.Controls.Add(input);
                inputs.Add(input);
            }
            var errorLabel = MakeLabel("");
            errorLabel.ForeColor = Color.Firebrick;
            errorLabel.Visible = false;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(errorLabel);
            var ok = MakeButton("确定");
            var cancel = MakeButton("取消");
            cancel.DialogResult = DialogResult.Cancel;
            ok.Click += (sender, e) =>
            {
                try
                {
                    commit(inputs.Select(input => input.Text).ToArray());
                    dialog.DialogResult = DialogResult.OK;
                }
                catch (FormatException error)
                {
                    errorLabel.Text = error.Message;
                    errorLabel.Visible = true;
                }
            };
            var footer = Buttons(ok, cancel);
            footer.FlowDirection = FlowDirection.RightToLeft;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(footer);
            dialog.CancelButton = cancel;
            if (!multiline) dialog.AcceptButton = ok;
            dialog.Controls.Add(layout);
            dialog.ActiveControl = inputs[inputs.Count - 1];
            dialog.ShowDialog(this);
        }
    }
}