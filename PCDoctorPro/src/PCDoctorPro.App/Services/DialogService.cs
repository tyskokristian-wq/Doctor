using System.Windows;

namespace PCDoctorPro.App.Services;

public sealed class DialogService
{
    public bool Confirm(string title, string message, string okText = "OK")
    {
        var result = MessageBox.Show(Application.Current.MainWindow, message, title,
            MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        return result == MessageBoxResult.OK;
    }

    public void ShowInfo(string title, string message)
        => MessageBox.Show(Application.Current.MainWindow, message, title,
            MessageBoxButton.OK, MessageBoxImage.Information);

    public void ShowError(string title, string message, string? technicalDetails = null)
    {
        var full = technicalDetails is null ? message : message + "\n\nTechnical details:\n" + technicalDetails;
        MessageBox.Show(Application.Current.MainWindow, full, title,
            MessageBoxButton.OK, MessageBoxImage.Error);
    }

    public string? SaveFile(string filter, string defaultName)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = filter, FileName = defaultName };
        return dlg.ShowDialog(Application.Current.MainWindow) == true ? dlg.FileName : null;
    }

    public string? OpenFile(string filter)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = filter };
        return dlg.ShowDialog(Application.Current.MainWindow) == true ? dlg.FileName : null;
    }

    public string? PickFolder()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog();
        return dlg.ShowDialog(Application.Current.MainWindow) == true ? dlg.FolderName : null;
    }
}
