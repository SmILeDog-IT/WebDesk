using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Timer = System.Windows.Forms.Timer;

internal sealed class LauncherWindow : Form
{
    private readonly string profile;
    private readonly WebsiteCatalog catalog;
    private readonly EventWaitHandle reopen;
    private readonly Timer reopenTimer = new Timer { Interval = 300 };
    private readonly NotifyIcon trayIcon = new NotifyIcon();
    private readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
    private readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill, ShowToolTips = true };
    private readonly ToolStrip toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Stretch = true };
    private readonly ToolStripButton back = new ToolStripButton("←") { ToolTipText = "后退", Enabled = false };
    private readonly ToolStripButton forward = new ToolStripButton("→") { ToolTipText = "前进", Enabled = false };
    private readonly ToolStripButton reload = new ToolStripButton("↻") { ToolTipText = "刷新", Enabled = false };
    private readonly ToolStripTextBox address = new ToolStripTextBox { ReadOnly = true, AutoSize = false };
    private readonly ToolStripButton memory = new ToolStripButton("内存占用") { Alignment = ToolStripItemAlignment.Right };
    private readonly Panel emptyState = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
    private Task<CoreWebView2Environment> browserEnvironment;
    private WebsiteMemoryWindow memoryWindow;
    private readonly ToolStripComboBox groupFilter = new ToolStripComboBox {
        DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 132
    };
    private List<SiteGroup> groups = new List<SiteGroup> { new SiteGroup(SiteGroup.DefaultName) };
    private bool updatingGroups;
    private bool exitRequested;
    private bool loaderConfigured;

    internal LauncherWindow(string profile, EventWaitHandle reopen)
    {
        this.profile = profile;
        this.reopen = reopen;
        catalog = new WebsiteCatalog(Path.GetDirectoryName(profile));
        Text = "WebDesk";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font = new Font("Microsoft YaHei UI", 9F);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        Size = new Size(Math.Min(1280, area.Width), Math.Min(840, area.Height));
        MinimumSize = new Size(480, 320);

        var settings = new ToolStripButton("网址设置") { Alignment = ToolStripItemAlignment.Right };
        settings.Click += EditSites;
        memory.Click += ShowMemory;
        back.Click += (sender, e) => CurrentPage.Browser.CoreWebView2.GoBack();
        forward.Click += (sender, e) => CurrentPage.Browser.CoreWebView2.GoForward();
        reload.Click += (sender, e) => ReloadCurrentPage();
        groupFilter.ToolTipText = "按分组查看标签页";
        groupFilter.SelectedIndexChanged += (sender, e) =>
        {
            if (updatingGroups) return;
            RefreshTabs();
            RememberSelectedGroup();
        };
        address.ToolTipText = "当前网页地址";
        toolbar.Items.AddRange(new ToolStripItem[] {
            back, forward, reload, new ToolStripSeparator(), groupFilter, settings, memory, address
        });
        toolbar.SizeChanged += (sender, e) => FitAddress();
        toolbar.HandleCreated += (sender, e) => FitAddress();

        tabs.SelectedIndexChanged += (sender, e) => UpdateNavigation();

        SetUpEmptyState();
        Controls.Add(tabs);
        Controls.Add(emptyState);
        Controls.Add(toolbar);

        trayMenu.Items.Add("打开窗口", null, RestoreFromTray);
        trayMenu.Items.Add("退出", null, ExitApplication);
        trayIcon.Text = Text;
        trayIcon.Icon = Icon ?? SystemIcons.Application;
        trayIcon.ContextMenuStrip = trayMenu;
        trayIcon.DoubleClick += RestoreFromTray;
        reopenTimer.Tick += (sender, e) =>
        {
            if (this.reopen.WaitOne(0)) RestoreFromTray(sender, e);
        };
    }

    private void FitAddress()
    {
        address.Width = Math.Max(90, toolbar.Width - groupFilter.Width - memory.GetPreferredSize(Size.Empty).Width - 238);
    }

    private void ShowMemory(object sender, EventArgs e)
    {
        if (memoryWindow != null)
        {
            if (memoryWindow.WindowState == FormWindowState.Minimized) memoryWindow.WindowState = FormWindowState.Normal;
            memoryWindow.Activate();
            return;
        }

        memoryWindow = new WebsiteMemoryWindow(
            () => tabs.TabPages.Cast<WebPage>().Select(page => new WebsiteMemoryWindow.Page(
                page.DisplayName, page.Home.AbsoluteUri, page.Browser.CoreWebView2)).ToArray(),
            () => browserEnvironment != null && browserEnvironment.Status == TaskStatus.RanToCompletion
                ? browserEnvironment.Result : null)
        {
            Font = Font,
            Icon = Icon
        };
        memoryWindow.FormClosed += (window, args) => memoryWindow = null;
        memoryWindow.Show(this);
    }

    private void SetUpEmptyState()
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        var center = new FlowLayoutPanel {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.None, Padding = new Padding(20)
        };
        var caption = new Label {
            AutoSize = true, Text = "当前没有网站", Margin = new Padding(0, 0, 0, 12)
        };
        var add = new Button { AutoSize = true, Text = "设置网址", Margin = new Padding(0) };
        add.Click += EditSites;
        center.Controls.Add(caption);
        center.Controls.Add(add);
        layout.Controls.Add(center, 0, 1);
        emptyState.Controls.Add(layout);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        reopenTimer.Start();
        try
        {
            groups = catalog.Load();
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "读取网址配置失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        Guid? lastGroup = null;
        try
        {
            lastGroup = catalog.LoadSelectedGroup();
        }
        catch (IOException error)
        {
            Trace.TraceWarning("无法读取上次选中的分组。" + error.Message);
        }
        catch (UnauthorizedAccessException error)
        {
            Trace.TraceWarning("无法读取上次选中的分组。" + error.Message);
        }
        RefreshGroups(lastGroup, false);
    }

    private WebPage CurrentPage { get { return tabs.SelectedTab as WebPage; } }

    private SiteGroup SelectedGroup { get { return groupFilter.SelectedItem as SiteGroup; } }

    private void EditSites(object sender, EventArgs e)
    {
        Guid? activeGroup = SelectedGroup == null ? (Guid?)null : SelectedGroup.Id;
        using (var dialog = new WebsiteSettings(groups, activeGroup, catalog.Save))
        {
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                groups = dialog.Groups;
                RefreshGroups(activeGroup, !activeGroup.HasValue && groupFilter.Items.Count > 1);
                RememberSelectedGroup();
            }
        }
    }

    private void RememberSelectedGroup()
    {
        var group = SelectedGroup;
        if (group == null) return;
        try
        {
            catalog.SaveSelectedGroup(group.Id);
        }
        catch (IOException error)
        {
            Trace.TraceWarning("无法记住选中的分组。" + error.Message);
        }
        catch (UnauthorizedAccessException error)
        {
            Trace.TraceWarning("无法记住选中的分组。" + error.Message);
        }
    }

    private void RefreshGroups(Guid? active, bool showAll)
    {
        updatingGroups = true;
        try
        {
            groupFilter.Items.Clear();
            groupFilter.Items.Add("全部网站");
            groupFilter.Items.AddRange(groups.ToArray());
            var group = showAll ? null : groups.FirstOrDefault(item => item.Id == active) ?? groups.FirstOrDefault();
            groupFilter.SelectedItem = (object)group ?? groupFilter.Items[0];
        }
        finally
        {
            updatingGroups = false;
        }
        RefreshTabs();
    }

    private void RefreshTabs()
    {
        var active = CurrentPage;
        var group = SelectedGroup;
        IEnumerable<SiteEntry> entries = group == null ? groups.SelectMany(item => item.Sites) : group.Sites;
        var existing = tabs.TabPages.Cast<WebPage>().ToDictionary(page => page.SiteId);
        var selected = new List<WebPage>();
        var newPages = new List<WebPage>();
        foreach (SiteEntry entry in entries)
        {
            WebPage page;
            if (!existing.TryGetValue(entry.Id, out page) || page.Home.AbsoluteUri != entry.Address.AbsoluteUri)
            {
                page = new WebPage(entry);
                newPages.Add(page);
            }
            else
            {
                page.UpdateEntry(entry);
            }
            selected.Add(page);
        }

        var retained = new HashSet<WebPage>(selected);
        tabs.SuspendLayout();
        try
        {
            foreach (WebPage page in tabs.TabPages.Cast<WebPage>().Where(page => !retained.Contains(page)).ToArray())
            {
                tabs.TabPages.Remove(page);
                page.Dispose();
            }
            for (int index = 0; index < selected.Count; index++)
            {
                WebPage page = selected[index];
                int oldIndex = tabs.TabPages.IndexOf(page);
                if (oldIndex == index) continue;
                if (oldIndex >= 0) tabs.TabPages.Remove(page);
                tabs.TabPages.Insert(index, page);
            }
            if (active != null && retained.Contains(active))
            {
                tabs.SelectedTab = active;
            }
            else if (tabs.TabCount > 0)
            {
                tabs.SelectedIndex = 0;
            }
            emptyState.Visible = selected.Count == 0;
        }
        finally
        {
            tabs.ResumeLayout();
        }

        foreach (WebPage page in newPages) OpenPage(page);
        UpdateNavigation();
        if (memoryWindow != null) memoryWindow.PagesChanged();
    }


    private Task<CoreWebView2Environment> GetBrowserEnvironment()
    {
        if (browserEnvironment == null || browserEnvironment.IsFaulted || browserEnvironment.IsCanceled)
        {
            if (!loaderConfigured)
            {
                CoreWebView2Environment.SetLoaderDllFolderPath(Program.PrepareLoader(Path.GetDirectoryName(profile)));
                loaderConfigured = true;
            }
            browserEnvironment = CoreWebView2Environment.CreateAsync(userDataFolder: profile);
        }
        return browserEnvironment;
    }

    private async void OpenPage(WebPage page)
    {
        if (page.Opening) return;
        page.Opening = true;
        page.Status.Text = "正在打开…";
        try
        {
            var environment = await GetBrowserEnvironment();
            if (page.IsDisposed || IsDisposed) return;

            await page.Browser.EnsureCoreWebView2Async(environment);
            if (page.IsDisposed || IsDisposed) return;

            var core = page.Browser.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.DocumentTitleChanged += (sender, e) =>
            {
                if (!page.IsDisposed) page.UpdateTitle(core.DocumentTitle);
            };
            core.SourceChanged += (sender, e) => UpdateNavigation();
            core.HistoryChanged += (sender, e) => UpdateNavigation();
            page.Status.Visible = false;
            page.Browser.Visible = true;
            core.Navigate(page.Home.AbsoluteUri);
        }
        catch (Exception error)
        {
            if (page.IsDisposed || IsDisposed) return;
            page.Status.Text = error is WebView2RuntimeNotFoundException
                ? "请安装 Microsoft Edge WebView2 Runtime，然后点击刷新。"
                : "网页组件启动失败。点击刷新重试。" + Environment.NewLine + error.Message;
            page.Status.Visible = true;
            page.Status.BringToFront();
        }
        finally
        {
            page.Opening = false;
            if (!IsDisposed && !Disposing) UpdateNavigation();
        }
    }

    private void UpdateNavigation()
    {
        if (IsDisposed || Disposing) return;
        var page = CurrentPage;
        var core = page == null || page.IsDisposed ? null : page.Browser.CoreWebView2;
        back.Enabled = core != null && core.CanGoBack;
        forward.Enabled = core != null && core.CanGoForward;
        reload.Enabled = page != null && !page.Opening;
        address.Text = core != null ? core.Source : page == null ? "" : page.Home.AbsoluteUri;
    }

    private void ReloadCurrentPage()
    {
        var page = CurrentPage;
        if (page == null) return;
        var core = page.Browser.CoreWebView2;
        if (core == null) OpenPage(page);
        else core.Reload();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel && !exitRequested && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            if (memoryWindow != null) memoryWindow.Close();
            trayIcon.Visible = true;
            Hide();
        }
    }

    private void RestoreFromTray(object sender, EventArgs e)
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        trayIcon.Visible = false;
    }

    private void ExitApplication(object sender, EventArgs e)
    {
        exitRequested = true;
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            reopenTimer.Dispose();
            trayIcon.Visible = false;
            trayIcon.Dispose();
            trayMenu.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class WebPage : TabPage
    {
        internal readonly Guid SiteId;
        internal readonly Uri Home;
        internal readonly WebView2 Browser = new WebView2 { Dock = DockStyle.Fill, Visible = false };
        internal readonly Label Status = new Label {
            TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill, Text = "正在打开…"
        };
        internal bool Opening;
        internal string DisplayName { get; private set; }
        private string siteName;
        private string pageTitle;

        internal WebPage(SiteEntry entry)
        {
            SiteId = entry.Id;
            Home = entry.Address;
            UpdateEntry(entry);
            Controls.Add(Browser);
            Controls.Add(Status);
        }

        internal void UpdateEntry(SiteEntry entry)
        {
            siteName = entry.Name;
            UpdateTitle(pageTitle);
        }

        internal void UpdateTitle(string documentTitle)
        {
            pageTitle = documentTitle;
            string label = siteName;
            if (label.Length == 0) label = string.IsNullOrWhiteSpace(pageTitle) ? Home.Authority : pageTitle;
            DisplayName = label;
            Text = label.Length > 32 ? label.Substring(0, 31) + "…" : label;
            ToolTipText = label + Environment.NewLine + Home.AbsoluteUri;
        }
    }

}
