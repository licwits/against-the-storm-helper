using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace AtsHelperSetup
{
    public static class InstallerProgram
    {
        private static bool _isEn = !CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

        private static string T(string zh, string en)
        {
            return _isEn ? en : zh;
        }

        private const string AppDisplayName = "风暴之城决策助手";
        private static string DisplayAppTitle { get { return T(AppDisplayName, "Against the Storm Helper"); } }
        private const string AppVersion = "1.1.0";
        private const string AppPublisher = "licwits";
        private const string AppExeName = "风暴之城决策助手.exe";
        private const string UninstallExeName = "卸载风暴之城决策助手.exe";
        private const string UninstallRegPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AgainstTheStormHelper";
        private const string PayloadResourceName = "AtsHelperPayload.zip";
        private const string ZipTopPrefix = "风暴之城决策助手/";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        public static int Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }

            if (args != null && args.Length >= 2 && string.Equals(args[0], "--verify-payload", StringComparison.OrdinalIgnoreCase))
                return VerifyPayload(args[1]);

            if (args != null && args.Length >= 1 && string.Equals(args[0], "--uninstall", StringComparison.OrdinalIgnoreCase))
                return RunUninstall();

            try
            {
                var app = new Application();
                var win = new SetupWindow();
                app.Run(win);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("安装程序启动失败：\n", "Installer failed to start:\n") + ex.Message, T(AppDisplayName + " 安装向导", "Against the Storm Helper Setup"), MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }

        private static int VerifyPayload(string targetDir)
        {
            try
            {
                ExtractPayload(targetDir, false);
                string exe = Path.Combine(targetDir, AppExeName);
                string db = Path.Combine(targetDir, "data", "game_db.json");
                string ico = Path.Combine(targetDir, "assets", "app.ico");
                bool ok = File.Exists(exe) && File.Exists(db) && File.Exists(ico);
                if (!ok)
                {
                    Console.Error.WriteLine("Verify failed: missing expected files in " + targetDir);
                    return 2;
                }
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Verify error: " + ex.ToString());
                return 1;
            }
        }

        internal static void ExtractPayload(string targetDir, bool preserveUserSettings)
        {
            if (!Directory.Exists(targetDir))
                Directory.CreateDirectory(targetDir);

            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream resStream = asm.GetManifestResourceStream(PayloadResourceName))
            {
                if (resStream == null)
                    throw new InvalidOperationException(T("安装包内缺少资源载荷：", "Missing installer payload resource: ") + PayloadResourceName);

                using (var zip = new ZipArchive(resStream, ZipArchiveMode.Read))
                {
                    foreach (var entry in zip.Entries)
                    {
                        string rel = entry.FullName.Replace('\\', '/');
                        if (rel.StartsWith(ZipTopPrefix, StringComparison.OrdinalIgnoreCase))
                            rel = rel.Substring(ZipTopPrefix.Length);
                        if (string.IsNullOrEmpty(rel)) continue;

                        string destPath = Path.Combine(targetDir, rel.Replace('/', Path.DirectorySeparatorChar));
                        if (rel.EndsWith("/"))
                        {
                            if (!Directory.Exists(destPath)) Directory.CreateDirectory(destPath);
                            continue;
                        }

                        if (preserveUserSettings
                            && string.Equals(rel, "data/user_settings.json", StringComparison.OrdinalIgnoreCase)
                            && File.Exists(destPath))
                        {
                            continue;
                        }

                        string parent = Path.GetDirectoryName(destPath);
                        if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                            Directory.CreateDirectory(parent);

                        using (Stream inS = entry.Open())
                        using (var outS = new FileStream(destPath, FileMode.Create, FileAccess.Write))
                        {
                            inS.CopyTo(outS);
                        }
                    }
                }
            }
        }

        internal static void StopRunningHelperInDir(string installDir)
        {
            try
            {
                string normDir = Path.GetFullPath(installDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                foreach (var p in Process.GetProcessesByName("风暴之城决策助手"))
                {
                    try
                    {
                        string procPath = p.MainModule != null ? p.MainModule.FileName : "";
                        if (!string.IsNullOrEmpty(procPath) && procPath.StartsWith(normDir, StringComparison.OrdinalIgnoreCase))
                        {
                            p.Kill();
                            p.WaitForExit(3000);
                        }
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }
        }

        private static int RunUninstall()
        {
            string myExe = Assembly.GetExecutingAssembly().Location;
            string installDir = Path.GetDirectoryName(myExe) ?? "";
            var confirm = MessageBox.Show(
                T("确定要卸载「" + AppDisplayName + "」吗？\n\n安装目录：\n" + installDir, "Are you sure you want to uninstall Against the Storm Helper?\n\nInstall directory:\n" + installDir),
                T(AppDisplayName + " 卸载程序", "Against the Storm Helper Uninstall"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return 0;

            try
            {
                string appExe = Path.Combine(installDir, AppExeName);
                if (File.Exists(appExe))
                {
                    try
                    {
                        var psi = new ProcessStartInfo
                        {
                            FileName = appExe,
                            Arguments = "--uninstall-autostart",
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            WorkingDirectory = installDir
                        };
                        var up = Process.Start(psi);
                        if (up != null) up.WaitForExit(4000);
                    }
                    catch { }
                }

                StopRunningHelperInDir(installDir);

                foreach (string lnkName in new[] { AppDisplayName, "Against the Storm Helper" })
                {
                    string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), lnkName + ".lnk");
                    if (File.Exists(desktopLnk)) { try { File.Delete(desktopLnk); } catch { } }

                    string startMenuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), lnkName);
                    if (Directory.Exists(startMenuDir)) { try { Directory.Delete(startMenuDir, true); } catch { } }
                }

                try { Registry.CurrentUser.DeleteSubKeyTree(UninstallRegPath, false); } catch { }

                if (!string.IsNullOrEmpty(installDir) && Directory.Exists(installDir))
                {
                    // Schedule removal after this process exits
                    var cmdPsi = new ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = "/c ping 127.0.0.1 -n 2 >nul & rmdir /s /q \"" + installDir.TrimEnd('\\') + "\"",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WorkingDirectory = Path.GetTempPath()
                    };
                    Process.Start(cmdPsi);
                }

                MessageBox.Show(T("已完成卸载！感谢使用「" + AppDisplayName + "」。", "Uninstall complete! Thanks for using Against the Storm Helper."), T(AppDisplayName + " 卸载程序", "Against the Storm Helper Uninstall"), MessageBoxButton.OK, MessageBoxImage.Information);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("卸载过程中发生错误：\n", "Error during uninstall:\n") + ex.Message, T(AppDisplayName + " 卸载程序", "Against the Storm Helper Uninstall"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return 1;
            }
        }

        internal static void CreateShortcut(string lnkPath, string targetPath, string workDir, string iconPath, string desc)
        {
            string parent = Path.GetDirectoryName(lnkPath);
            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                Directory.CreateDirectory(parent);

            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type scType = shortcut.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workDir });
            scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { desc });
            if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { iconPath + ",0" });
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }

        internal static void RegisterUninstallEntry(string installDir, string exePath, string icoPath, string uninstallExePath)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(UninstallRegPath))
            {
                if (key == null) return;
                key.SetValue("DisplayName", DisplayAppTitle);
                key.SetValue("DisplayVersion", AppVersion);
                key.SetValue("Publisher", AppPublisher);
                key.SetValue("DisplayIcon", File.Exists(icoPath) ? icoPath : exePath);
                key.SetValue("InstallLocation", installDir);
                key.SetValue("UninstallString", "\"" + uninstallExePath + "\" --uninstall");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        internal class SetupWindow : Window
        {
            private TextBox _dirBox;
            private CheckBox _chkDesktop;
            private CheckBox _chkStartMenu;
            private CheckBox _chkAutoStart;
            private CheckBox _chkLaunchNow;
            private TextBlock _statusText;
            private Button _installBtn;

            private static Brush Hex(string h)
            {
                return (Brush)new BrushConverter().ConvertFromString(h);
            }

            public SetupWindow()
            {
                Width = 540;
                Height = 420;
                ResizeMode = ResizeMode.NoResize;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                Background = Hex("#111722");
                Foreground = Hex("#F2F5FA");
                FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");

                try
                {
                    using (var assoc = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location))
                    {
                        if (assoc != null)
                            this.Icon = Imaging.CreateBitmapSourceFromHIcon(assoc.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    }
                }
                catch { }

                BuildSetupContent();
            }

            private void BuildSetupContent()
            {
                bool keepDesktop = _chkDesktop != null ? (_chkDesktop.IsChecked == true) : true;
                bool keepStartMenu = _chkStartMenu != null ? (_chkStartMenu.IsChecked == true) : true;
                bool keepAutoStart = _chkAutoStart != null ? (_chkAutoStart.IsChecked == true) : true;
                bool keepLaunchNow = _chkLaunchNow != null ? (_chkLaunchNow.IsChecked == true) : true;
                string keepDir = _dirBox != null ? _dirBox.Text : null;

                Title = T(AppDisplayName + " v" + AppVersion + " 安装向导", "Against the Storm Helper v" + AppVersion + " Setup");

                var root = new DockPanel { Margin = new Thickness(22, 18, 22, 18), LastChildFill = true };
                Content = root;

                // Header
                var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
                DockPanel.SetDock(hdr, Dock.Top);

                var langBtn = new Button
                {
                    Content = _isEn ? "简体中文" : "English",
                    Height = 26,
                    Padding = new Thickness(10, 0, 10, 0),
                    Background = Hex("#243044"),
                    Foreground = Hex("#FFD36B"),
                    BorderBrush = Hex("#4B5F80"),
                    BorderThickness = new Thickness(1),
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Top,
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                langBtn.Click += (s, e) => { _isEn = !_isEn; BuildSetupContent(); };
                DockPanel.SetDock(langBtn, Dock.Right);
                hdr.Children.Add(langBtn);

                if (this.Icon != null)
                {
                    var img = new Image { Source = this.Icon, Width = 52, Height = 52, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    DockPanel.SetDock(img, Dock.Left);
                    hdr.Children.Add(img);
                }
                var hText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                hText.Children.Add(new TextBlock { Text = DisplayAppTitle + "  v" + AppVersion, FontSize = 19, FontWeight = FontWeights.Bold, Foreground = Hex("#FFD36B") });
                hText.Children.Add(new TextBlock { Text = T("原生 Windows 桌面伴侣 · 免 Mod · 不注入内存 · 支持随 Steam 游戏自动启停", "Native Windows Companion · No Mods · No Injection · Steam Auto-Launch"), FontSize = 11.2, Foreground = Hex("#B8C5D8"), Margin = new Thickness(0, 3, 0, 0) });
                hdr.Children.Add(hText);
                root.Children.Add(hdr);

                // Footer Buttons
                var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
                DockPanel.SetDock(footer, Dock.Bottom);
                _installBtn = new Button
                {
                    Content = T("立即安装", "Install"),
                    Width = 118,
                    Height = 36,
                    Background = Hex("#D9A441"),
                    Foreground = Hex("#111722"),
                    FontWeight = FontWeights.Bold,
                    FontSize = 13.5,
                    BorderThickness = new Thickness(0),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                _installBtn.Click += OnInstallClick;
                DockPanel.SetDock(_installBtn, Dock.Right);
                footer.Children.Add(_installBtn);

                var cancelBtn = new Button
                {
                    Content = T("取消", "Cancel"),
                    Width = 78,
                    Height = 36,
                    Margin = new Thickness(0, 0, 8, 0),
                    Background = Hex("#243044"),
                    Foreground = Hex("#D2DCEB"),
                    FontSize = 12.5,
                    BorderBrush = Hex("#3D4E6B"),
                    BorderThickness = new Thickness(1),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                cancelBtn.Click += (s, e) => Close();
                DockPanel.SetDock(cancelBtn, Dock.Right);
                footer.Children.Add(cancelBtn);

                _statusText = new TextBlock { Text = T("无需管理员权限，默认安装到当前用户目录。", "No admin rights required; installs to user folder."), FontSize = 11.5, Foreground = Hex("#9FB0C9"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
                footer.Children.Add(_statusText);
                root.Children.Add(footer);

                // Body Card
                var card = new Border
                {
                    Background = Hex("#192231"),
                    BorderBrush = Hex("#34445F"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(16, 14, 16, 14)
                };
                var sp = new StackPanel();
                card.Child = sp;

                sp.Children.Add(new TextBlock { Text = T("安装目录：", "Install directory:"), FontSize = 12.5, Foreground = Hex("#EAEFF7"), Margin = new Thickness(0, 0, 0, 6) });
                var dirRow = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
                var browseBtn = new Button
                {
                    Content = T("浏览...", "Browse..."),
                    Width = 74,
                    Margin = new Thickness(8, 0, 0, 0),
                    Background = Hex("#26324A"),
                    Foreground = Hex("#FFD36B"),
                    BorderBrush = Hex("#4B5F80"),
                    BorderThickness = new Thickness(1),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                browseBtn.Click += (s, e) =>
                {
                    using (var fbd = new System.Windows.Forms.FolderBrowserDialog())
                    {
                        fbd.Description = T("选择「风暴之城决策助手」安装位置", "Select installation folder for Against the Storm Helper");
                        fbd.SelectedPath = _dirBox.Text;
                        if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                            _dirBox.Text = fbd.SelectedPath;
                    }
                };
                DockPanel.SetDock(browseBtn, Dock.Right);
                dirRow.Children.Add(browseBtn);

                string defaultDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs",
                    "AgainstTheStormHelper");
                _dirBox = new TextBox
                {
                    Text = !string.IsNullOrEmpty(keepDir) ? keepDir : defaultDir,
                    Padding = new Thickness(8, 6, 8, 6),
                    Background = Hex("#0F151F"),
                    Foreground = Brushes.White,
                    CaretBrush = Hex("#FFD36B"),
                    BorderBrush = Hex("#455775"),
                    BorderThickness = new Thickness(1),
                    FontSize = 12
                };
                dirRow.Children.Add(_dirBox);
                sp.Children.Add(dirRow);

                _chkDesktop = MakeCheck(T("创建桌面快捷方式", "Create Desktop shortcut"), keepDesktop);
                _chkStartMenu = MakeCheck(T("创建开始菜单快捷方式", "Create Start Menu shortcut"), keepStartMenu);
                _chkAutoStart = MakeCheck(T("开启「随《风暴之城》自动启停」（推荐）", "Enable Auto-Launch & Auto-Close with Steam game (recommended)"), keepAutoStart);
                _chkLaunchNow = MakeCheck(T("安装完成后立即启动小助手", "Launch Helper after installation"), keepLaunchNow);
                sp.Children.Add(_chkDesktop);
                sp.Children.Add(_chkStartMenu);
                sp.Children.Add(_chkAutoStart);
                sp.Children.Add(_chkLaunchNow);

                sp.Children.Add(new TextBlock
                {
                    Text = T("提示：支持简体中文与 English 双语界面及 OCR 识别，游戏设为「无边框窗口 / 窗口模式」体验最佳。", "Tip: Supports Chinese & English UI and live OCR. Borderless Windowed mode is recommended."),
                    FontSize = 11,
                    Foreground = Hex("#9FB0C9"),
                    Margin = new Thickness(0, 10, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                });

                root.Children.Add(card);
            }

            private static CheckBox MakeCheck(string text, bool isChecked)
            {
                return new CheckBox
                {
                    Content = text,
                    IsChecked = isChecked,
                    Foreground = Hex("#EAEFF7"),
                    FontSize = 12.5,
                    Margin = new Thickness(0, 0, 0, 8)
                };
            }

            private void OnInstallClick(object sender, RoutedEventArgs e)
            {
                string targetDir = (_dirBox.Text ?? "").Trim();
                if (string.IsNullOrEmpty(targetDir))
                {
                    MessageBox.Show(T("请选择有效的安装目录。", "Please choose a valid installation directory."), DisplayAppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                _installBtn.IsEnabled = false;
                _statusText.Text = T("正在解压安装文件...", "Extracting files...");
                _statusText.Foreground = Hex("#FFD36B");

                try
                {
                    StopRunningHelperInDir(targetDir);
                    ExtractPayload(targetDir, true);

                    string exePath = Path.Combine(targetDir, AppExeName);
                    string icoPath = Path.Combine(targetDir, "assets", "app.ico");
                    string uninstPath = Path.Combine(targetDir, UninstallExeName);

                    try
                    {
                        string myPath = Assembly.GetExecutingAssembly().Location;
                        if (!string.Equals(Path.GetFullPath(myPath), Path.GetFullPath(uninstPath), StringComparison.OrdinalIgnoreCase))
                            File.Copy(myPath, uninstPath, true);
                    }
                    catch { }

                    RegisterUninstallEntry(targetDir, exePath, icoPath, uninstPath);

                    string shortcutDesc = T("风暴之城 实时决策助手", "Against the Storm Real-Time Decision Helper");
                    string uninstLabel = T("卸载风暴之城决策助手", "Uninstall Against the Storm Helper");
                    if (_chkDesktop.IsChecked == true)
                    {
                        string dLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), DisplayAppTitle + ".lnk");
                        CreateShortcut(dLnk, exePath, targetDir, icoPath, shortcutDesc);
                    }
                    if (_chkStartMenu.IsChecked == true)
                    {
                        string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), DisplayAppTitle);
                        CreateShortcut(Path.Combine(smDir, DisplayAppTitle + ".lnk"), exePath, targetDir, icoPath, shortcutDesc);
                        CreateShortcut(Path.Combine(smDir, uninstLabel + ".lnk"), uninstPath, targetDir, icoPath, uninstLabel);
                    }
                    if (_chkAutoStart.IsChecked == true && File.Exists(exePath))
                    {
                        var psi = new ProcessStartInfo
                        {
                            FileName = exePath,
                            Arguments = "--install-autostart",
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            WorkingDirectory = targetDir
                        };
                        var p = Process.Start(psi);
                        if (p != null) p.WaitForExit(5000);
                    }
                    if (_chkLaunchNow.IsChecked == true && File.Exists(exePath))
                    {
                        var psi = new ProcessStartInfo
                        {
                            FileName = exePath,
                            UseShellExecute = false,
                            WorkingDirectory = targetDir
                        };
                        Process.Start(psi);
                    }

                    _statusText.Text = T("✅ 安装完成！", "✅ Installation complete!");
                    _statusText.Foreground = Hex("#5CF29A");
                    MessageBox.Show(
                        T("安装成功！\n\n安装位置：" + targetDir + "\n\n日常按 Alt+Q 可快速呼出/隐藏助手窗口。", "Installation complete!\n\nLocation: " + targetDir + "\n\nPress Alt+Q anytime to toggle the helper window."),
                        T(AppDisplayName + " 安装完成", "Against the Storm Helper Installed"),
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    Close();
                }
                catch (Exception ex)
                {
                    _installBtn.IsEnabled = true;
                    _statusText.Text = T("安装失败：", "Install failed: ") + ex.Message;
                    _statusText.Foreground = Hex("#FF6F61");
                    MessageBox.Show(T("安装失败：\n", "Installation failed:\n") + ex.Message, T(AppDisplayName + " 安装向导", "Against the Storm Helper Setup"), MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
    }
}
