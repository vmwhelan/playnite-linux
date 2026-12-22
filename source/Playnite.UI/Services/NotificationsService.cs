using Avalonia.Threading;
using Playnite.SDK;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

namespace Playnite.UI.Services
{
    /// <summary>
    /// Upstream's notifications (INotificationsAPI): problems Playnite ran into, listed under the bell in the top
    /// panel until dismissed. A message with the id of one already listed replaces it; clicking a message runs
    /// its action and dismisses it.
    /// </summary>
    public sealed class NotificationsService : INotificationsAPI, INotifyPropertyChanged
    {
        public ObservableCollection<NotificationMessage> Messages { get; } = new();

        public int Count => Messages.Count;

        public bool HasMessages => Messages.Count > 0;

        public event PropertyChangedEventHandler PropertyChanged;

        public NotificationsService()
        {
            Messages.CollectionChanged += (_, _) =>
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasMessages)));
            };
        }

        private static void OnUi(Action action)
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                action();
            }
            else
            {
                Dispatcher.UIThread.Post(action);
            }
        }

        public void Add(NotificationMessage message)
        {
            if (message == null)
            {
                return;
            }

            OnUi(() =>
            {
                var index = Messages.ToList().FindIndex(a => a.Id == message.Id);
                message.Closed += (_, _) => Messages.Remove(message);
                message.Activated += (_, _) =>
                {
                    Messages.Remove(message);
                    message.ActivationAction?.Invoke();
                };
                if (index >= 0)
                {
                    Messages[index] = message;
                }
                else
                {
                    Messages.Insert(0, message);
                }

                Playnite.SDK.LogManager.GetLogger().Warn($"Notification {message.Id}: {message.Text}");
            });
        }

        public void Add(string id, string text, NotificationType type) => Add(new NotificationMessage(id, text, type));

        public void Add(string id, string text, NotificationType type, Action action) => Add(new NotificationMessage(id, text, type, action));

        public void Remove(string id) => OnUi(() =>
        {
            foreach (var message in Messages.Where(a => a.Id == id).ToList())
            {
                Messages.Remove(message);
            }
        });

        /// <summary>Removes every message whose id starts with <paramref name="prefix"/> (a library update's old errors).</summary>
        public void RemoveWithPrefix(string prefix) => OnUi(() =>
        {
            foreach (var message in Messages.Where(a => a.Id.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            {
                Messages.Remove(message);
            }
        });

        public void RemoveAll() => OnUi(Messages.Clear);

        /// <summary>The panel's "Dismiss all".</summary>
        public System.Windows.Input.ICommand DismissAllCommand => dismissAll ??= new CommunityToolkit.Mvvm.Input.RelayCommand(RemoveAll);
        private System.Windows.Input.ICommand dismissAll;
    }
}
