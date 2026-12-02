using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: AssemblyTitle("WebDesk")]
[assembly: AssemblyProduct("WebDesk 桌面版")]
[assembly: AssemblyDescription("在独立窗口中打开自定义网站")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]

internal static class Program
{
    private const string LoaderName = "WebView2Loader.dll";
    private const string LicenseResource = "WebView2.License.txt";

    [STAThread]
    private static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += ResolveWebViewAssembly;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Length == 1 && args[0] == "--license")
        {
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly()
                .GetManifestResourceStream(LicenseResource)))
            {
                MessageBox.Show(reader.ReadToEnd(), "Microsoft WebView2 许可",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return;
        }

        const string instanceName = @"Local\WebDesk-4fa79d40-34ea-47f6-90ac-3d574162895c";
        using (var reopen = new EventWaitHandle(false, EventResetMode.AutoReset, instanceName + "-reopen"))
        {
            bool firstInstance;
            using (var instance = new Mutex(true, instanceName, out firstInstance))
            {
                if (!firstInstance)
                {
                    reopen.Set();
                    return;
                }

                try
                {
                    string profile = Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER");
                    if (string.IsNullOrWhiteSpace(profile))
                    {
                        profile = Path.Combine(Environment.GetFolderPath(
                            Environment.SpecialFolder.LocalApplicationData), "WebDesk", "Profile");
                    }

                    using (var window = new LauncherWindow(Path.GetFullPath(profile), reopen))
                    {
                        Application.Run(window);
                    }
                }
                finally
                {
                    instance.ReleaseMutex();
                }
            }
        }
    }

    private static Assembly ResolveWebViewAssembly(object sender, ResolveEventArgs args)
    {
        string name = new AssemblyName(args.Name).Name;
        if (name != "Microsoft.Web.WebView2.Core" && name != "Microsoft.Web.WebView2.WinForms")
        {
            return null;
        }

        return Assembly.Load(ReadResource(name + ".dll"));
    }

    private static byte[] ReadResource(string name)
    {
        using (Stream source = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using (var buffer = new MemoryStream())
        {
            source.CopyTo(buffer);
            return buffer.ToArray();
        }
    }

    internal static string PrepareLoader(string appDataFolder)
    {
        string folder = Path.Combine(appDataFolder, "WebView2 SDK", "1.0.4078.44-x64");
        Directory.CreateDirectory(folder);

        string path = Path.Combine(folder, LoaderName);
        byte[] loader = ReadResource(LoaderName);
        if (!File.Exists(path))
        {
            string stagingPath = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(stagingPath, loader);
                try
                {
                    File.Move(stagingPath, path);
                }
                catch (IOException)
                {
                    if (!File.Exists(path))
                    {
                        throw;
                    }
                }
            }
            finally
            {
                File.Delete(stagingPath);
            }
        }

        if (!File.ReadAllBytes(path).SequenceEqual(loader))
        {
            throw new InvalidDataException("WebView2 加载组件与程序内置版本不一致。");
        }
        return folder;
    }
}
