using System.ComponentModel;
using System.Windows;
using WanxiangManager.ViewModels;

namespace WanxiangManager.Views;

public partial class MainWindow : Window
{
    public bool AllowRealClose { get; set; }

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowRealClose && DataContext is MainViewModel vm && vm.Settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            vm.NotifyBalloon?.Invoke("万象拼音助手", "已最小化到系统托盘并在后台运行定时任务。双击托盘图标可重新打开。");
            return;
        }

        base.OnClosing(e);
    }
}
