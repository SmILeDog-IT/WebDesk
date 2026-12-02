# WebDesk

WebDesk 是一个 Windows 桌面网页启动器。把常用网站按用途分组，用独立窗口和标签页打开。

## 下载与使用

从 GitHub 仓库的 **Releases** 下载 `WebDesk-v*-windows-x64.zip`，解压后双击 `WebDesk.exe`。需要 64 位 Windows、.NET Framework 4.8 和 Microsoft Edge WebView2 Runtime。网站内容需要联网加载。

1. 点击右上角 **网址设置**，创建分组。添加单个网址时可以填写网站名称，也可以用 **批量添加** 每行输入一个网址。
2. 保存后用顶部下拉框切换分组。首次启动打开第一组，之后恢复上次选中的分组。切组会关闭上一组的页面，选择 **全部网站** 会打开所有组。
3. 点击 **内存占用**，查看当前打开的标签页、实际网址和渲染进程的内存。窗口打开时每两秒刷新一次。
4. 点窗口右上角的 × 收进系统托盘。双击托盘图标恢复窗口，右键选 **退出** 关闭程序。

内存以 WebView2 进程的工作集（当前驻留在物理内存中的页面）为口径。多个标签共用的渲染进程会显示在各自的「共享」列，WebView2 合计按进程去重。浏览器进程、GPU 进程以及当前无法归到标签页的进程计入「公共及未归属」。如果窗口提示运行时版本过旧，更新 Microsoft Edge WebView2 Runtime 后可查看标签页内存。

网址分组和选中记录保存在 `%LOCALAPPDATA%\WebDesk`，网站登录数据保存在该目录下的 `Profile` 文件夹。登录保持时间由网站决定。

## 从源码构建

在 64 位 Windows 上用 PowerShell 打开仓库目录，运行以下命令。脚本会下载并校验指定版本的 WebView2 SDK，构建结果是 `bin\WebDesk.exe`。

```powershell
.\Build.ps1
```

已有 SDK 包时可以通过 `-SdkPackage` 指定本地 `.nupkg`。运行 `Package.ps1` 生成发布 ZIP 和 SHA-256 校验文件，默认输出到 `dist`。

```powershell
.\Package.ps1
```

## 发布新版本

更新 `Program.cs` 里的程序集版本和 `CHANGELOG.md`。把版本提交推到 GitHub 后，推送对应的 `v主版本.次版本.修订版本` 标签。GitHub Actions 会构建 Windows x64 版、校验标签与程序版本，并把 ZIP 及其 SHA-256 文件附到 Release。

Microsoft WebView2 SDK 的许可见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。
