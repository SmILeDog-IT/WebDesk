using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

internal sealed class WebsiteMemoryWindow : Form
{
    private const string Unavailable = "—";
    private const string UnsupportedRuntime = "当前 WebView2 Runtime 不支持标签页内存统计，请更新运行时。";
    private readonly Func<Page[]> getPages;
    private readonly Func<CoreWebView2Environment> getEnvironment;
    private readonly Timer timer = new Timer { Interval = 2000 };
    private readonly ListView rows = new ListView {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, ShowItemToolTips = true,
        HeaderStyle = ColumnHeaderStyle.Nonclickable
    };
    private readonly Label summary = new Label {
        Dock = DockStyle.Bottom, Height = 58, Padding = new Padding(8), TextAlign = ContentAlignment.MiddleLeft
    };
    private bool sampling;
    private bool runtimeUnsupported;
    private int pageVersion;

    internal WebsiteMemoryWindow(Func<Page[]> getPages, Func<CoreWebView2Environment> getEnvironment)
    {
        this.getPages = getPages;
        this.getEnvironment = getEnvironment;
        Text = "WebDesk 内存占用";
        AutoScaleMode = AutoScaleMode.Dpi;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(840, 420);
        MinimumSize = new Size(580, 230);
        rows.Columns.Add("标签页", 160);
        rows.Columns.Add("当前网址", 390);
        rows.Columns.Add("独占渲染", 116, HorizontalAlignment.Right);
        rows.Columns.Add("共享渲染", 116, HorizontalAlignment.Right);
        rows.ClientSizeChanged += (sender, e) =>
        {
            rows.Columns[1].Width = Math.Max(140,
                rows.ClientSize.Width - rows.Columns[0].Width - rows.Columns[2].Width - rows.Columns[3].Width - 4);
        };
        Controls.Add(rows);
        Controls.Add(summary);
        timer.Tick += (sender, e) => RefreshMemory();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        timer.Start();
        PagesChanged();
    }

    internal void PagesChanged()
    {
        pageVersion++;
        rows.Items.Clear();
        ShowPending(getPages(), "正在读取内存占用…");
        RefreshMemory();
    }

    private async void RefreshMemory()
    {
        if (sampling || runtimeUnsupported || !Visible || WindowState == FormWindowState.Minimized) return;
        Page[] pages = getPages();
        if (pages.Length == 0) return;
        CoreWebView2Environment environment = getEnvironment();
        if (environment == null || pages.All(page => page.Browser == null))
        {
            ShowPending(pages, "等待网页组件就绪…");
            return;
        }

        int version = pageVersion;
        sampling = true;
        try
        {
            var processes = await environment.GetProcessExtendedInfosAsync();
            if (!CanApply(version)) return;

            pages = getPages();
            var mainFrames = pages.Select(page => page.Browser == null ? 0u : page.Browser.FrameId).ToArray();
            var rendererRoots = new Dictionary<int, HashSet<uint>>();
            var processIds = new HashSet<int>();
            foreach (var process in processes)
            {
                var info = process.ProcessInfo;
                processIds.Add(info.ProcessId);
                if (info.Kind == CoreWebView2ProcessKind.Renderer)
                {
                    rendererRoots[info.ProcessId] = new HashSet<uint>(process.AssociatedFrameInfos.Select(GetRootFrameId));
                }
            }

            var workingSets = await Task.Run(() => ReadWorkingSets(processIds));
            if (CanApply(version)) ShowSample(pages, mainFrames, rendererRoots, processIds, workingSets);
        }
        catch (NotImplementedException)
        {
            if (!IsDisposed && !Disposing)
            {
                runtimeUnsupported = true;
                timer.Stop();
                ShowPending(getPages(), UnsupportedRuntime);
            }
        }
        catch (COMException error)
        {
            ShowSampleError(version, error);
        }
        catch (InvalidOperationException error)
        {
            ShowSampleError(version, error);
        }
        catch (Win32Exception error)
        {
            ShowSampleError(version, error);
        }
        finally
        {
            sampling = false;
        }
    }

    private void ShowSampleError(int version, Exception error)
    {
        if (CanApply(version)) ShowPending(getPages(), "暂时无法读取进程内存，将自动重试。");
        Trace.TraceWarning("无法读取 WebView2 进程内存。" + error.Message);
    }

    private bool CanApply(int version)
    {
        return !IsDisposed && !Disposing && pageVersion == version;
    }

    private static uint GetRootFrameId(CoreWebView2FrameInfo frame)
    {
        var parent = frame.ParentFrameInfo;
        while (parent != null)
        {
            frame = parent;
            parent = frame.ParentFrameInfo;
        }
        return frame.FrameId;
    }

    private static Dictionary<int, long> ReadWorkingSets(HashSet<int> processIds)
    {
        var workingSets = new Dictionary<int, long>();
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                if (!processIds.Contains(process.Id)) continue;
                try
                {
                    workingSets.Add(process.Id, process.WorkingSet64);
                }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
            }
        }
        return workingSets;
    }

    private void ShowSample(Page[] pages, uint[] mainFrames, Dictionary<int, HashSet<uint>> rendererRoots,
        HashSet<int> processIds, Dictionary<int, long> workingSets)
    {
        var attributed = new HashSet<int>();
        rows.BeginUpdate();
        try
        {
            for (int i = 0; i < pages.Length; i++)
            {
                var renderers = rendererRoots.Where(item => mainFrames[i] != 0 && item.Value.Contains(mainFrames[i])).ToArray();
                attributed.UnionWith(renderers.Select(item => item.Key));
                string exclusive = Unavailable;
                string shared = Unavailable;
                if (renderers.Length > 0)
                {
                    exclusive = FormatRendererMemory(renderers.Where(item => item.Value.Count == 1).Select(item => item.Key), workingSets);
                    shared = FormatRendererMemory(renderers.Where(item => item.Value.Count > 1).Select(item => item.Key), workingSets);
                }
                UpdateRow(i, pages[i], exclusive, shared);
            }
        }
        finally
        {
            rows.EndUpdate();
        }

        long total = workingSets.Values.Sum();
        long common = SumWorkingSets(processIds.Except(attributed), workingSets);
        string status = workingSets.Count == processIds.Count ? "— 表示暂未取到标签页数据" : "部分进程数据暂不可用";
        summary.Text = "WebView2 工作集合计 " + FormatMemory(total) + "    公共及未归属 " + FormatMemory(common)
            + Environment.NewLine + "每 2 秒更新，合计按进程去重。" + status + "。";
    }

    private static string FormatRendererMemory(IEnumerable<int> processIds, Dictionary<int, long> workingSets)
    {
        long bytes = 0;
        foreach (int processId in processIds)
        {
            long workingSet;
            if (!workingSets.TryGetValue(processId, out workingSet)) return Unavailable;
            bytes += workingSet;
        }
        return FormatMemory(bytes);
    }

    private static long SumWorkingSets(IEnumerable<int> processIds, Dictionary<int, long> workingSets)
    {
        return processIds.Where(workingSets.ContainsKey).Sum(id => workingSets[id]);
    }

    private void ShowPending(Page[] pages, string message)
    {
        for (int i = 0; i < pages.Length; i++) UpdateRow(i, pages[i], Unavailable, Unavailable);
        summary.Text = pages.Length == 0 ? "当前没有打开的标签页。" : runtimeUnsupported ? UnsupportedRuntime : message;
    }

    private void UpdateRow(int index, Page page, string exclusive, string shared)
    {
        var item = index < rows.Items.Count ? rows.Items[index] : rows.Items.Add(new ListViewItem(new string[4]));
        item.Text = page.Name;
        item.SubItems[1].Text = page.Address;
        item.SubItems[2].Text = exclusive;
        item.SubItems[3].Text = shared;
        item.ToolTipText = page.Name + Environment.NewLine + page.Address;
    }

    private static string FormatMemory(long bytes)
    {
        return (bytes / (1024d * 1024d)).ToString("N1") + " MiB";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }

    internal sealed class Page
    {
        internal readonly string Name;
        internal readonly string Address;
        internal readonly CoreWebView2 Browser;

        internal Page(string name, string address, CoreWebView2 browser)
        {
            Name = name;
            Browser = browser;
            string source = browser == null ? null : browser.Source;
            Address = string.IsNullOrEmpty(source) ? address : source;
        }
    }
}
