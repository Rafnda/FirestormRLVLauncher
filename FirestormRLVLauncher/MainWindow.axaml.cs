using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Desktop.Robot;
using Desktop.Robot.Extensions;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Xml;

namespace FirestormRLVLauncher
{

    public class StatusMessage {
        public required string Message { get; set; }
        public required string Color { get; set; }
    }

    [SupportedOSPlatform("windows")]
    public partial class MainWindow : Window
    {
        private ObservableCollection<StatusMessage> _statusMessages;
        
        public string _firestormSettings;
        public LoginData? _loginData;
        public bool _running = false;

        public MainWindow()
        {
            InitializeComponent();
            _statusMessages = new ObservableCollection<StatusMessage>();
            this.StatusList.ItemsSource = _statusMessages;
            _firestormSettings = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) + "\\Firestorm_x64\\user_settings\\settings.xml";
            Settings.LoadSettings();
            this.FirestormExeText.Text = Settings._firestormExe;
            if (Settings._lastLoginFile != null)
                LoadLogin(Settings._lastLoginFile);
        }

        private async void CreateProfile_Click(object? sender, RoutedEventArgs e) {
            LoginDetailsWindow detailsWindow = new LoginDetailsWindow();
            await detailsWindow.ShowDialog(this);
            if (detailsWindow._login == null)
                return;
            _loginData = detailsWindow._login;
            ShowLoginData();
        }

        private void OpenFolder_Click(object? sender, RoutedEventArgs e) {
            if (_loginData == null || _loginData._filePath == null)
                return;
            string? folderPath = Path.GetDirectoryName(_loginData._filePath);
            if (folderPath != null && Directory.Exists(folderPath)) {
                Process.Start(new ProcessStartInfo()
                {
                    FileName = folderPath,
                    UseShellExecute = true,
                    Verb = "open"
                });
            }
        }

        private async void LoadLogin_Click(object? sender, RoutedEventArgs e) {
            TopLevel? topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null)
                return;

            List<FilePickerFileType> fileTypes = new List<FilePickerFileType> {
                new FilePickerFileType("Login Files") { Patterns = new[] { "*.login.enc", "*.enc" } }
            };

            Avalonia.Platform.Storage.IStorageFolder? startFolder = null;
            if (!string.IsNullOrEmpty(Settings._lastLoginFile)) {
                string? folderPath = Path.GetDirectoryName(Settings._lastLoginFile);
                if (!string.IsNullOrEmpty(folderPath)) {
                    try {
                        startFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(folderPath);
                    }
                    catch (Exception) { }
                }
            }

            FilePickerOpenOptions openOptions = new FilePickerOpenOptions
            {
                Title = "Load login",
                FileTypeFilter = fileTypes,
                AllowMultiple = false,
                SuggestedStartLocation = startFolder
            };

            IReadOnlyList<Avalonia.Platform.Storage.IStorageFile> files = await topLevel.StorageProvider.OpenFilePickerAsync(openOptions);
            if (files.Count == 0)
                return; // cancelled

            string? localPath = files[0].TryGetLocalPath();
            if (string.IsNullOrEmpty(localPath))
                return;

            LoadLogin(localPath);
        }

        public void LoadLogin(string filePath) {
            try {
                LoginData loginData = new LoginData(filePath) 
                { 
                    _onLoadError = AppendStatus 
                };
                _loginData = loginData;
                Settings._lastLoginFile = filePath;
                Settings.SaveSettings();
                if (loginData._userName == string.Empty)
                    AppendStatus(Path.GetFileName(filePath) + " incomplete\n  This probably means the encryption key changed.", true);
                else
                    AppendStatus("Loaded login from " + Path.GetFileName(filePath));
            }
            catch (Exception ex) {
                _loginData = null;
                AppendStatus("Failed to load " + Path.GetFileName(filePath) + ": " + ex.Message + "\n  Wrong file type or the encryption key changed.", true);
            }
            ShowLoginData();
        }

        private async void EditExe_Click(object? sender, RoutedEventArgs e) {
            TopLevel? topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) 
                return;

            Avalonia.Platform.Storage.IStorageFolder? startFolder = null;
            if (!string.IsNullOrEmpty(Settings._firestormExe)) {
                string? folderPath = Path.GetDirectoryName(Settings._firestormExe);
                if (!string.IsNullOrEmpty(folderPath)) {
                    try {
                        startFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(folderPath);
                    }
                    catch (Exception) { }
                }
            }

            FilePickerOpenOptions openOptions = new FilePickerOpenOptions
            {
                Title = "Select Firestorm Executable",
                FileTypeFilter = new List<FilePickerFileType> { new FilePickerFileType("EXE Executable") { Patterns = new[] { "*.exe" } } },
                AllowMultiple = false,
                SuggestedStartLocation = startFolder
            };

            IReadOnlyList<Avalonia.Platform.Storage.IStorageFile> files = await topLevel.StorageProvider.OpenFilePickerAsync(openOptions);
            if (files.Count > 0) {
                Settings._firestormExe = files[0].Path.LocalPath;
                this.FirestormExeText.Text = Settings._firestormExe;
                Settings.SaveSettings();
                if (_loginData != null && _loginData._locked.Value == 0)
                    _loginData.UpdateExeHash();
            }
        }

        private async void LockButton_Click(object? sender, RoutedEventArgs e) {
            if (_loginData == null)
                return;

            Button lockBtn = new Button { Name = "LockConfirmButton", Content = "Lock", Width = 80 };
            Button cancelBtn = new Button { Name = "CancelButton", Content = "Cancel", Width = 80 };
            string message = "Are you sure you want to lock this login? This can't be undone until the set online time has elapsed!";
            if (_loginData._elapsedMinutes.Value > 3)
                message += "\n\nNote: Elapsed time will be reset.";
            Window confirmDialog = new Window
            {
                Title = "Confirm Lock",
                Width = 300,
                Height = 150,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel
                {
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    Spacing = 16,
                    Margin = new Avalonia.Thickness(10),
                    Children =
                    {
                        new TextBlock { 
                            Text = message,
                            TextWrapping = Avalonia.Media.TextWrapping.Wrap
                        },
                        new StackPanel
                        {
                            Orientation = Avalonia.Layout.Orientation.Horizontal,
                            Spacing = 8,
                            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom,
                            Children =
                            {
                                lockBtn, cancelBtn
                            }
                        }
                    }
                }
            };

            bool confirmed = false;
            if (lockBtn != null)
                lockBtn.Click += (s, e) => { confirmed = true; confirmDialog.Close(); };
            if (cancelBtn != null)
                cancelBtn.Click += (s, e) => confirmDialog.Close();

            await confirmDialog.ShowDialog(this);

            if (!confirmed)
                return;

            _loginData._locked.Value = 1;
            _loginData._elapsedMinutes.Value = 0;
            _loginData.SaveLogin();
            ShowLoginData();
            AppendStatus("Locked login: " + Path.GetFileName(_loginData._filePath));
        }

        private async void EditButton_Click(object sender, RoutedEventArgs e) {
            if (_loginData == null)
                return;
            if (_loginData._locked.Value == 0) {
                LoginDetailsWindow profileWindow = new LoginDetailsWindow(_loginData);
                await profileWindow.ShowDialog(this);
                //_loginData = profileWindow._login;
                ShowLoginData();
            }
            else {
                AddTimeWindow addTimeWindow = new AddTimeWindow(_loginData); 
                await addTimeWindow.ShowDialog(this);
                if (addTimeWindow.accepted) {
                    ShowLoginData();
                    AppendStatus("Lock time changed to " +  (_loginData._totalMinutes.Value/60).ToString() + " hours");
                }
            }
        }

        public void ShowLoginData() {
            if (_loginData == null || _loginData._userName == string.Empty) {
                this.CurrentFile.Text = "None";
                this.LoginName.Text = "N/A";
                this.LaunchButton.IsEnabled = false;
                this.LockButton.IsEnabled = false;
                this.EditButton.IsEnabled = false;
            }
            else {
                this.CurrentFile.Text = Path.GetFileName(_loginData._filePath);
                this.LoginName.Text = _loginData._userName;
                ShowLoginTime();
                this.LaunchButton.IsEnabled = !_running;
                this.LockButton.IsEnabled = _loginData._locked.Value == 0;
                this.EditButton.IsEnabled = true;
                this.EditButton.Content = _loginData._locked.Value == 0 ? "Edit" : "Add";
            }
        }

        private void ShowLoginTime() {
            if (_loginData == null) return;

            if (_loginData._locked.Value != 0)
                this.TimeText.Text = "Locked: ";
            else
                this.TimeText.Text = "Time: ";
            double elapsedHours = _loginData._elapsedMinutes.Value / 60.0;
            this.TimeText.Text += elapsedHours.ToString("F1") + " / " + (_loginData._totalMinutes.Value / 60).ToString() + " hours";
        }



        private async void LaunchButton_Click(object? sender, RoutedEventArgs e)
        {
            Button? launchButton = this.FindControl<Button>("LaunchButton");
            if (launchButton == null)
                return;
            launchButton.IsEnabled = false;
            launchButton.Content = "Starting";
            _running = true;

            if (!ModifyFirestormSettings())
                goto Fail;

            Process? process = await LaunchProc();
            if (process == null)
                goto Fail;

            await Task.Delay(1000);
            IntPtr? wnd = await WaitForLoadedWindow(process);
            if (wnd == null)
                goto Fail;

            bool success = await Login(wnd.Value);
            if (!success) {
                process.Kill(); // As password may be leaked on timeout without
                goto Fail;
            }

            _ = MonitorProcessAsync(process);
            AppendStatus("Keep this application running to have the time count.");
            return;

        Fail:
            launchButton.IsEnabled = true;
            launchButton.Content = "Login";
            _running = false;
            
        }

        private async Task MonitorProcessAsync(Process proc)
        {
            int seconds = 0;
            Button? launchButton = this.FindControl<Button>("LaunchButton");
            if (launchButton == null)
                return;

            launchButton.Content = "Running";

            try {
                while (!proc.HasExited) {
                    await Task.Delay(1000);
                    seconds++;
                    if (seconds == 60) {
                        seconds = 0;
                        if (_loginData != null) {
                            _loginData._elapsedMinutes.Value++;
                            if (_loginData._locked.Value != 0 && _loginData._elapsedMinutes.Value >= _loginData._totalMinutes.Value) {
                                Dispatcher.UIThread.Post(() => AppendStatus("Lock duration completed. Unlocking login details."));
                                _loginData._locked.Value = 0;
                                Dispatcher.UIThread.Post(() => ShowLoginData());
                            }
                            else
                                Dispatcher.UIThread.Post(() => ShowLoginTime());
                            _loginData.SaveLogin();

                        }
                    }
                }

                // Process has exited
                Dispatcher.UIThread.Post(() => {
                    launchButton.Content = "Login";
                    launchButton.IsEnabled = true;
                    _running = false;
                    AppendStatus("Firestorm has closed");
                });
            }
            catch (Exception) {
                Dispatcher.UIThread.Post(() => {
                    AppendStatus("Firestorm Process was disposed or other error");
                    launchButton.Content = "Login";
                    launchButton.IsEnabled = true;
                    _running = false;
                });
            }
        }

        public bool ModifyFirestormSettings() {
            if (CheckFirestormSettings())
                return true;
            if (!File.Exists(_firestormSettings)) {
                AppendStatus("Settings file not found: " + _firestormSettings, true);
                return false;
            }
            AppendStatus("User settings path: " + _firestormSettings);
            XmlDocument doc = new XmlDocument();
            doc.Load(_firestormSettings);
            XmlNode? root = doc.DocumentElement;
            if (root == null) {
                AppendStatus("Failed to load root", true);
                return false;
            }
            root = root.SelectSingleNode("map");
            if (root == null) {
                AppendStatus("Failed to load map", true);
                return false;
            }
            XmlNodeList? keys = root.SelectNodes("key");
            if (keys == null) {
                AppendStatus("Failed to load keys", true);
                return false;
            }
            //Don't remember password
            SetFirestormSetting(doc, root, keys, "FSRememberUsername", "0");
            SetFirestormSetting(doc, root, keys, "RememberPassword", "0");
            //No start location selection
            SetFirestormSetting(doc, root, keys, "ShowStartLocation", "0");
            //Enable RLV
            SetFirestormSetting(doc, root, keys, "RestrainedLove", "1");
            //No OOC chat - can still be enabled at runtime
            SetFirestormSetting(doc, root, keys, "RestrainedLoveCanOOC", "0");
            // Save changes
            try {
                doc.Save(_firestormSettings);
                AppendStatus("Modified Firestorm settings.xml");
            }
            catch (Exception ex) {
                AppendStatus("Failed to save settings.xml: " + ex.Message, true);
                return false;
            }

            return true;
        }

        public void SetFirestormSetting(XmlDocument doc, XmlNode rootMap, XmlNodeList keys, string keyName, string value) {
            XmlNode? keyNode = null;
            foreach (XmlNode key in keys) {
                if (key.InnerText == keyName) {
                    keyNode = key;
                    break;
                }
            }
            if (keyNode != null) {
                AppendStatus(keyName + " already exists, removing");
                XmlNode? remMap = keyNode.NextSibling;
                if (remMap != null)
                    rootMap.RemoveChild(remMap);
                rootMap.RemoveChild(keyNode);
                keyNode = null;
            }
            if (keyNode == null) {
                keyNode = doc.CreateNode(XmlNodeType.Element, "key", null);
                keyNode.InnerText = keyName;
                XmlNode remMap = doc.CreateNode(XmlNodeType.Element, "map", null);
                XmlNode node = doc.CreateNode(XmlNodeType.Element, "key", null); node.InnerText = "Comment"; remMap.AppendChild(node);
                node = doc.CreateNode(XmlNodeType.Element, "string", null); node.InnerText = keyName; remMap.AppendChild(node);
                node = doc.CreateNode(XmlNodeType.Element, "key", null); node.InnerText = "Type"; remMap.AppendChild(node);
                node = doc.CreateNode(XmlNodeType.Element, "string", null); node.InnerText = "Boolean"; remMap.AppendChild(node);
                node = doc.CreateNode(XmlNodeType.Element, "key", null); node.InnerText = "Value"; remMap.AppendChild(node);
                node = doc.CreateNode(XmlNodeType.Element, "boolean", null); node.InnerText = value; remMap.AppendChild(node);
                rootMap.AppendChild(keyNode);
                rootMap.AppendChild(remMap);
            }
        }

        public bool CheckFirestormSettings() {
            if (!File.Exists(this._firestormSettings)) {
                AppendStatus("Settings file not found: " + _firestormSettings, true);
                return false;
            }
            XmlDocument doc = new XmlDocument();
            doc.Load(_firestormSettings);
            XmlNode? root = doc.DocumentElement;
            if (root == null) {
                AppendStatus("Failed to load root", true);
                return false;
            }
            root = root.SelectSingleNode("map");
            if (root == null) {
                AppendStatus("Failed to load map", true);
                return false;
            }
            XmlNodeList? keys = root.SelectNodes("key");
            if (keys == null) {
                AppendStatus("Failed to load keys", true);
                return false;
            }
            bool ok = true;
            ok = ok && CheckValue(keys, "FSRememberUsername", "0");
            ok = ok && CheckValue(keys, "RememberPassword", "0");
            ok = ok && CheckValue(keys, "ShowStartLocation", "0");
            ok = ok && CheckValue(keys, "RestrainedLove", "1");
            ok = ok && CheckValue(keys, "RestrainedLoveCanOOC", "0");
            return ok;
        }
        public bool CheckValue(XmlNodeList keys, string keyName, string expectedValue) {
            foreach (XmlNode key in keys) {
                if (key.InnerText == keyName) {
                    XmlNode? map = key.NextSibling;
                    if (map != null) {
                        XmlNodeList? innerKeys = map.SelectNodes("key");
                        if (innerKeys == null)
                            return false;
                        foreach (XmlNode innerKey in innerKeys) {
                            if (innerKey.InnerText == "Value") {
                                XmlNode? valueNode = innerKey.NextSibling;
                                if (valueNode != null && valueNode.InnerText == expectedValue) {
                                    return true;
                                }
                            }
                        }
                    }
                    break;
                }
            }
            AppendStatus("Firestorm setting " + keyName + " is not set to " + expectedValue, true);
            return false;
        }


        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool IsWindow(IntPtr hWnd);

        public async Task<Process?> LaunchProc() {
            if (!File.Exists(Settings._firestormExe)) {
                AppendStatus("Firestorm executable not found: " + Settings._firestormExe, true);
                return null;
            }
            if (_loginData == null) {
                AppendStatus("No login data loaded", true);
                return null;
            }
            SHA256 sha = SHA256.Create();
            byte[] exeHash = sha.ComputeHash(File.ReadAllBytes(Settings._firestormExe));
            if (!exeHash.SequenceEqual(_loginData._exeHash.Value)) {
                if (_loginData._locked.Value == 0) {
                    _loginData.UpdateExeHash();
                    AppendStatus("Updated Firestorm executable for this login.");
                }
                else {
                    AppendStatus("Invalid Firestorm executable. Please use the same version as on creation of the login file.", true);
                    return null;
                }
            }
            Process? proc = null;
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = Settings._firestormExe,
                    UseShellExecute = true
                };
                proc = System.Diagnostics.Process.Start(psi);
                if (proc != null) {
                    AppendStatus("Launched");
                    
                }
                else
                    AppendStatus("Process failed to start.", true);
            }
            catch (System.Exception)
            {
                AppendStatus("Launch failed", true);
            }

            if (proc != null) {
                //Wait for the main window handle to be available
                int waitTime = 0;
                while (waitTime < 4000)
                {
                    if (proc.MainWindowHandle != IntPtr.Zero)
                    {
                        AppendStatus("Main window handle obtained after " + waitTime.ToString() + ".");
                        break;
                    }
                    await Task.Delay(100);
                    waitTime += 100;
                }

                //Wait for the loading floater to close
                waitTime = 0;
                while (true)
                {
                    if (!IsWindow(proc.MainWindowHandle))
                    {
                        AppendStatus("Loading floater closed after " + waitTime.ToString() + ".");
                        break;
                    }
                    await Task.Delay(100);
                    waitTime += 100;
                    if (waitTime > 40000) {
                        AppendStatus("Loading floater still open after 40s.", true);
                        break;
                    }
                }
                if (!CheckFirestormSettings()) {
                    File.Copy(_firestormSettings, _firestormSettings + ".bak", true);
                    return null;
                }
            }

            return proc;
        }



        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        public IntPtr? GetProcessWindow(Process process) {
            IntPtr found = IntPtr.Zero;
            List<IntPtr> windows = new List<IntPtr>();
            int maxColorCount = 0;

            EnumWindows(delegate (IntPtr wnd, IntPtr param)
            {
                uint wndProcessId;
                GetWindowThreadProcessId(wnd, out wndProcessId);
                if (wndProcessId == process.Id) {
                    StringBuilder sb = new StringBuilder(100);
                    GetWindowText(wnd, sb, sb.Capacity);
                    string title = sb.ToString();
                    RECT rc;
                    GetWindowRect(wnd, out rc);
                    if (rc.Width >= 100) {
                        int colorCount = WindowColors(wnd);
                        if (title.StartsWith("Firestorm") && title.Length > 10) {
                            AppendStatus("Window " + wnd.ToString() + " for process " + process.Id.ToString() + " width: " + rc.Width + " colors " + colorCount + " title: \"" + title + "\"");
                            maxColorCount = colorCount;
                            windows.Add(wnd);
                        }
                        else
                            AppendStatus("Other window " + wnd.ToString() + " for process " + process.Id.ToString() + " width: " + rc.Width + " colors " + colorCount + " title: \"" + title + "\"");
                    }
                }
                return true; //return true here so that we iterate all windows
            }, IntPtr.Zero);

            if (windows.Count > 0)
                return windows[windows.Count - 1];
            return null;
        }



        public async Task<IntPtr?> WaitForLoadedWindow(Process process) {
            IntPtr? hwnd = GetProcessWindow(process);
            if (hwnd == null)
                return null;

            int waitTime = 0;
            int shouldHaveColorsTime = 3000;
            int previousDifferentColors = 0;
            int unchanged = 0;
            int errors = 0;
            while (waitTime < 20000 && errors < 7) {
                int differentColors = WindowColors(hwnd.Value);
                if (differentColors == 0) {
                    AppendStatus("Window appears to be closed after " + waitTime.ToString() + "ms", true);
                    hwnd = GetProcessWindow(process);
                    errors++;
                }
                else if (differentColors <= 50 && waitTime >= shouldHaveColorsTime) {
                    StringBuilder sb = new StringBuilder(100);
                    GetWindowText(hwnd.Value, sb, sb.Capacity);
                    AppendStatus("Window empty after " + waitTime.ToString() + "ms, colors: " + differentColors.ToString(), waitTime > 10000);
                    SaveScreenshot(hwnd.Value, "window_capture_" + waitTime.ToString());
                    hwnd = GetProcessWindow(process);
                    errors++;
                    shouldHaveColorsTime += 2000;
                }
                else if (differentColors != previousDifferentColors) {
                    AppendStatus("Different colors: " + differentColors.ToString() + " at " + waitTime.ToString() + "ms");
                    previousDifferentColors = differentColors;
                    unchanged = 0;
                }
                else {
                    unchanged++;
                    if (differentColors > 50 && unchanged > 5) {
                        AppendStatus("Window appears to be loaded after " + waitTime.ToString() + "ms");
                        return hwnd;
                    }
                }
                await Task.Delay(100);
                waitTime += 100;
            }
            if (hwnd != null) {
                StringBuilder sb = new StringBuilder(100);
                GetWindowText(hwnd.Value, sb, sb.Capacity);
                if (sb.ToString().StartsWith("Firestorm")) {
                    AppendStatus("Window still doesn't look right, but titled right: " + sb.ToString(), true);
                    return hwnd;
                }
            }
            AppendStatus("Failed to find the Firestorm window", true);
            return null;
        }

        public int WindowColors(IntPtr hwnd) {
            try {
                System.Drawing.Bitmap bmp = PrintWindow(hwnd);
                Color lastColor = Color.Green;
                int differentColors = 0;
                for (int y = 2; y < bmp.Height - 2; y++) {
                    Color color = bmp.GetPixel(bmp.Width / 2, y);
                    if (color != lastColor)
                        differentColors++;
                    lastColor = color;
                }
                return differentColors;
            }
            catch (Exception ex) {
                AppendStatus("Failed to capture screen: " + ex.Message, true);
                return 0;
            }
        }

        public void SaveScreenshot(IntPtr hwnd, string fileName) {
            try {
                System.Drawing.Bitmap bmp = PrintWindow(hwnd);
                bmp.Save(fileName + ".png", ImageFormat.Png);
            }
            catch (Exception ex) {
                AppendStatus("Failed to save screen: " + ex.Message, true);
            }
        }

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")]
        public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, int nFlags);
        public static System.Drawing.Bitmap PrintWindow(IntPtr hwnd)
        {
            RECT rc;
            GetWindowRect(hwnd, out rc);

            System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(rc.Width, rc.Height, PixelFormat.Format32bppArgb);
            Graphics gfxBmp = Graphics.FromImage(bmp);
            IntPtr hdcBitmap = gfxBmp.GetHdc();

            bool success = PrintWindow(hwnd, hdcBitmap, 0);
            if (!success)
                throw new Exception("PrintWindow failed");

            gfxBmp.ReleaseHdc(hdcBitmap);
            gfxBmp.Dispose();

            return bmp;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("USER32.DLL")]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        public bool CheckForegroundWindow(IntPtr targetWnd) {
            IntPtr wnd = GetForegroundWindow();
            //Check process ID
            if (wnd != targetWnd) {
                AppendStatus("Foreground window is not correct - keep the Firestorm window selected while starting!", true);
                return false;
            }

            if (IsLoggedIn(wnd) != 0) {
                AppendStatus("Already logged in!", true);
                return false;
            }
            return true;
        }

        public int IsLoggedIn(IntPtr wnd) {
            StringBuilder sb = new StringBuilder(100);
            GetWindowText(wnd, sb, sb.Capacity);
            string title = sb.ToString();
            if (title.Length == 0) 
                return -1; //window lost
            if (title.EndsWith("resident")) 
                return 1; //login process
            else if (title.Contains(" - ")) {
                if (char.IsUpper(_loginData._userName[0])) {
                    if (char.IsLower(title.Split(" - ")[1][0])) {
                        return 1;
                    }
                }
                return 2; //Successfully logged in
            }
            return 0; //No info (Firestorm-Release...)
        }


        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("USER32.dll")]
        static extern short GetKeyState(int key);

        public async Task<bool> Login(IntPtr firestormWnd) {
            int i = 0;
            while (i < 5 && GetForegroundWindow() != firestormWnd) {
                AppendStatus("Waiting for Firestorm window to be in foreground...");
                SetForegroundWindow(firestormWnd);
                await Task.Delay(300);
                i++;
            }
            if (!CheckFirestormSettings())
                return false;
            if (_loginData == null)
                return false;
            if (Clipboard == null) {
                AppendStatus("Clipboard is not available.", true);
                return false;
            }
            string? prevClipboard = await Clipboard.TryGetTextAsync();
            if (!CheckForegroundWindow(firestormWnd))
                return false;
            Robot robot = new Robot();
            //Handle capslock
            if ((GetKeyState(0x14) & 0x0001) != 0) {
                robot.KeyPress(Key.CapsLock);
                await Task.Delay(10);
            }

            // Close possible dropdown menu
            robot.KeyPress(Key.Esc);
            await Task.Delay(10);

            await TypeAndPaste(robot, _loginData._userName);
            await Task.Delay(70);
            robot.KeyPress(Key.Tab);
            if (!CheckForegroundWindow(firestormWnd))
                return false;
            await TypeAndPaste(robot, _loginData.GetPassword());
            await Task.Delay(60);
            robot.KeyPress(Key.Enter);
            await Task.Delay(10);
            robot.KeyPress(Key.Enter);
            AppendStatus("Logging in.");
            if (prevClipboard != null)
                await Clipboard.SetTextAsync(prevClipboard);
            else
                await Clipboard.ClearAsync();
            await Task.Delay(500);
            if (IsLoggedIn(firestormWnd) == 0) {
                AppendStatus("Login input seems to have failed.", true);
                return false;
            }
            i = 0;
            int titleFails = 0;
            while (i < 1200) {
                int loggedIn = IsLoggedIn(firestormWnd);
                if (loggedIn == 2) {
                    AppendStatus("Logged in successfully.");
                    return true;
                }
                else if (loggedIn == 0) { // Usually doesn't happen, but rarely does
                    if (titleFails == 0)
                        AppendStatus("Window title incomplete.");
                    titleFails++;
                }
                else if (loggedIn == -1) { //Window lost - user closed probably
                    AppendStatus("Login failed - window title lost.", true);
                    return false;
                }
                await Task.Delay(100);
                i++;
            }
            AppendStatus("Login seems to have timed out due to SL servers.", true);
            return false;
        }

        private async Task TypeAndPaste(Robot robot, string text) {
            foreach (char c in text) {
                if (char.IsLetterOrDigit(c)) {

                    if (char.IsUpper(c)) {
                        robot.KeyDown(Key.Shift);
                        robot.KeyPress(c);
                        robot.KeyUp(Key.Shift);
                    }
                    else {
                        robot.KeyPress(c);
                    }
                }
                else {
                    await Clipboard.SetTextAsync(c.ToString());
                    robot.CombineKeys(Key.Control, Key.V);
                    await Task.Delay(10);
                }
            }
        }


        public void AppendStatus(string message, bool error = false) {
            string color;
            Avalonia.Media.SolidColorBrush s = this.CurrentFile.Foreground as Avalonia.Media.SolidColorBrush;
            if (s != null && s.Color.R > 200) // Dark mode
                color = error ? "Red" : "White";
            else // Bright mode
                color = error ? "DarkRed" : "Black";

            var text = $"[{DateTime.Now:HH:mm:ss}] {message}";
            Dispatcher.UIThread.Post(() =>
            {
                StatusMessage status = new StatusMessage { Message = text, Color = color };
                _statusMessages.Add(status);
                this.StatusList.ScrollIntoView(status);
            });
        }

        private async void CopyStatusMessage_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (StatusList.SelectedItem is StatusMessage status)
            {
                var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
                if (clipboard is not null)
                {
                    await clipboard.SetTextAsync(status.Message);
                }
            }
        }

        private async void CopyAllStatusMessage_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (_statusMessages.Count > 0)
            {
                var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
                if (clipboard is not null)
                {
                    var allText = string.Join(Environment.NewLine, _statusMessages.Select(m => m.Message));
                    await clipboard.SetTextAsync(allText);
                }
            }
        }
    }
}
