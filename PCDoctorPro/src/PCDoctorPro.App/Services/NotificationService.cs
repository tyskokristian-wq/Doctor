using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.App.Services;

public sealed class NotificationService : ObservableObject
{
    public ObservableCollection<AppAlert> Alerts { get; } = new();

    public int UnreadCount => Alerts.Count(a => !a.Acknowledged);

    public void Push(AppAlert alert)
    {
        App.Current.Dispatcher.Invoke(() =>
        {
            Alerts.Insert(0, alert);
            while (Alerts.Count > 200) Alerts.RemoveAt(Alerts.Count - 1);
            OnPropertyChanged(nameof(UnreadCount));
        });
    }

    public void AcknowledgeAll()
    {
        for (var i = 0; i < Alerts.Count; i++)
            Alerts[i] = Alerts[i] with { Acknowledged = true };
        OnPropertyChanged(nameof(UnreadCount));
    }
}
