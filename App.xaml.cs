using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows;
using WanxiangManager.ViewModels;
using WanxiangManager.Views;
using Forms = System.Windows.Forms;

namespace WanxiangManager;

public partial class App : System.Windows.Application
{
    private const string MutexName = "WanxiangManager_SingleInstance_Mutex_v1";
    private Mutex? _singleInstanceMutex;
    private Forms.NotifyIcon? _trayIcon;
    private Icon? _generatedIcon;
    private MainViewModel? _viewModel;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "万象拼音助手已在后台运行，请在系统托盘查看图标。",
                "万象拼音助手",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _viewModel = new MainViewModel();
        _mainWindow = new MainWindow(_viewModel);
        MainWindow = _mainWindow;

        SetupTrayIcon();

        _viewModel.NotifyBalloon = (title, text) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                _trayIcon?.ShowBalloonTip(4000, title, text, Forms.ToolTipIcon.Info);
            });
        };

        bool startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if (!startMinimized)
        {
            _mainWindow.Show();
        }
    }

    private void SetupTrayIcon()
    {
        _generatedIcon = CreateAppTrayIcon();

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("打开万象拼音助手", null, (_, _) => ShowMainWindow());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("立即检查更新", null, (_, _) => _viewModel?.CheckUpdatesCommand.Execute(null));
        menu.Items.Add("更新小狼毫引擎", null, (_, _) => _viewModel?.UpdateWeaselNowCommand.Execute(null));
        menu.Items.Add("重新部署小狼毫", null, (_, _) => _viewModel?.DeployCommand.Execute(null));
        menu.Items.Add("重启小狼毫服务", null, (_, _) => _viewModel?.RestartServerCommand.Execute(null));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => ExitApplication());

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = _generatedIcon,
            Text = "万象拼音助手 (Rime)",
            Visible = true,
            ContextMenuStrip = menu
        };
        _trayIcon.DoubleClick += (_, _) => ShowMainWindow();
    }

    private void ShowMainWindow()
    {
        if (_mainWindow == null) return;
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }
        _mainWindow.Activate();
        _viewModel?.RefreshEnvironment();
    }

    private void ExitApplication()
    {
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _generatedIcon?.Dispose();
        _viewModel?.Dispose();

        if (_mainWindow != null)
        {
            _mainWindow.AllowRealClose = true;
            _mainWindow.Close();
        }

        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }

    private static Icon CreateAppTrayIcon()
    {
        try
        {
            var resourceInfo = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (resourceInfo?.Stream != null)
            {
                using var stream = resourceInfo.Stream;
                return new Icon(stream, new System.Drawing.Size(32, 32));
            }
        }
        catch
        {
            // Fallback below.
        }

        try
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
            {
                var extracted = Icon.ExtractAssociatedIcon(exePath);
                if (extracted != null) return extracted;
            }
        }
        catch
        {
            // Fallback below.
        }

        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var bgBrush = new SolidBrush(Color.FromArgb(15, 108, 189));
        g.FillEllipse(bgBrush, 1, 1, 30, 30);

        using var font = new Font("Microsoft YaHei UI", 14, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(Color.White);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("象", font, textBrush, new RectangleF(0, 1, 32, 32), sf);

        IntPtr hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }
}
