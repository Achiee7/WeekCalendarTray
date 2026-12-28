using System.Windows;
using W = System.Windows.Controls;
using MessageBox = System.Windows.MessageBox;

namespace WeekCalendarTray;

public partial class SettingsWindow
{
    private bool _accountsReady;
    private CloudService Cloud => _syncCoordinator.Cloud;
    private readonly CancellationTokenSource _accountsCancel = new();
    private readonly HashSet<string> _expanded = [];

    private async Task LoadAccounts()
    {
        try
        {
            await Cloud.Load();
            if (_isClosed) return;
            _accountsReady = true;
            Cloud.Refreshed += AccountRefresh;
            DrawAccounts();
        }
        catch
        {
            _accountsReady = false;
            AccountsPanel.IsEnabled = false;
            AccountHint.Text = "Encrypted account storage could not be opened. Your saved data is unchanged.";
        }
    }

    private void AccountRefresh() => Dispatcher.InvokeAsync(DrawAccounts);

    private void Google_Click(object sender, RoutedEventArgs e) => Connect(Service.Google);
    private void Microsoft_Click(object sender, RoutedEventArgs e) => Connect(Service.Microsoft);

    private void Connect(Service provider, string? key = null) =>
        _ = AccountAction(async () =>
        {
            SetStatus("Finish sign-in in your browser. Close Settings to cancel.");
            await Cloud.Connect(provider, key, _accountsCancel.Token);
            if (!_isClosed)
            {
                _syncCoordinator.NotifySettingsChanged();
                SetStatus("Choose which calendars to sync below.");
            }
        });

    private async Task AccountAction(Func<Task> action)
    {
        if (!TryBeginOperation()) { DrawAccounts(); return; }
        AccountsPanel.IsEnabled = false;
        try
        {
            SetStatus("Saving…");
            await action();
            if (!_isClosed && StatusText.Text == "Saving…") SetStatus("Calendar settings saved.");
        }
        catch (OperationCanceledException) { SetStatus("Sign-in or sync cancelled."); }
        catch (ReconnectRequired) { SetStatus("Choose the same account and grant calendar access."); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SetStatus("Could not complete the request. Check your connection, permissions and pending changes.");
        }
        finally
        {
            if (!_isClosed)
            {
                SetBusy(false);
                AccountsPanel.IsEnabled = true;
                DrawAccounts();
            }
        }
    }

    private static W.TextBlock Note(string content)
    {
        var label = new W.TextBlock { Text = content, TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 5) };
        label.SetResourceReference(ForegroundProperty, "MutedTextBrush");
        return label;
    }

    private static W.Button ActionButton(W.Panel panel, string title, Action run)
    {
        var button = new W.Button { Content = title, Margin = new(0, 3, 6, 4), Padding = new(8, 3, 8, 3) };
        button.Click += (_, _) => run();
        panel.Children.Add(button);
        return button;
    }

    private bool Confirm(string message) => MessageBox.Show(this, message, "Week Calendar Tray",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void DrawAccounts()
    {
        if (_isClosed) return;
        // WPF reports both buttons disabled while the parent panel is loading.
        var googleReady = ClientSettings.Current.Ready(Service.Google);
        var microsoftReady = ClientSettings.Current.Ready(Service.Microsoft);
        GoogleButton.IsEnabled = googleReady;
        MicrosoftButton.IsEnabled = microsoftReady;
        AccountHint.Text = (GoogleButton.Visibility == Visibility.Visible && !googleReady) || !microsoftReady
            ? "Disabled providers are awaiting developer registration in this build."
            : "Account changes save immediately. Only checked calendars sync. Work accounts may require administrator approval.";
        AccountList.Children.Clear();
        var state = Cloud.State;
        if (state.DefaultCalendar != null)
            ActionButton(AccountList, "Use this PC as default", () => _ = AccountAction(() => Cloud.Default(null)));
        foreach (var a in state.Accounts)
        {
            var body = new W.StackPanel { Margin = new(18, 3, 0, 8) };
            var status = a.Reconnect ? "Reconnect required" : a.Failures > 0 ?
                $"Sync paused · retry after {a.RetryAfter?.ToLocalTime():g}" :
                $"{a.Calendars.Count(c => c.Selected)} selected";
            var group = new W.Expander
            {
                Header = $"{a.Provider} · {a.Label}   {status}", Content = body, Margin = new(0, 10, 0, 0),
                IsExpanded = _expanded.Contains(a.Key) || a.Calendars.All(c => !c.Selected)
            };
            group.SetResourceReference(ForegroundProperty, "PrimaryTextBrush");
            group.Expanded += (_, _) => _expanded.Add(a.Key);
            group.Collapsed += (_, _) => _expanded.Remove(a.Key);
            AccountList.Children.Add(group);
            var menu = new W.WrapPanel();
            body.Children.Add(menu);
            ActionButton(menu, "Reconnect", () => Connect(a.Provider, a.Key)).IsEnabled =
                ClientSettings.Current.Ready(a.Provider);
            ActionButton(menu, "Disconnect", () =>
            {
                if (a.Calendars.Any(x => x.Changes.Length > 0))
                { SetStatus("Resolve queued changes before disconnecting."); return; }
                if (Confirm("Remove this account, cached events and tokens from this PC? Remote events stay in place."))
                    _ = AccountAction(() => Cloud.Disconnect(a.Key));
            });
            foreach (var c in a.Calendars.OrderByDescending(c => c.Primary).ThenBy(c => c.Name))
                DrawCalendar(body, c, state.DefaultCalendar == c.Key);
        }
    }

    private static string When(Appointment a) => a.AllDay
        ? $"{a.Start.Date:d} – {a.End.Date.AddDays(-1):d} · all day"
        : $"{a.Start.LocalDateTime:g} – {a.End.LocalDateTime:g}";

    private static bool ContainsId(string? url, string id)
    {
        if (string.IsNullOrEmpty(url)) return false;
        try { return Uri.UnescapeDataString(url).Contains(id, StringComparison.OrdinalIgnoreCase); }
        catch (UriFormatException) { return false; }
    }

    private void DrawCalendar(W.Panel body, RemoteCalendar c, bool primary)
    {
        var toggle = new W.CheckBox
        {
            Content = c.Name + (!c.Available ? " · access lost" : !c.Writable ? " · read only" : primary ? " · default" : ""),
            IsChecked = c.Selected, IsEnabled = c.Available && c.Changes.Length == 0, Margin = new(0, 9, 0, 2)
        };
        toggle.Click += (_, _) => _ = AccountAction(async () =>
        {
            await Cloud.Select(c.Key, !c.Selected, c.Color);
            if (!c.Selected) Cloud.Refresh(true);
        });
        body.Children.Add(toggle);
        if (!c.Selected) return;
        body.Children.Add(Note(c.LastSync is { } time ? $"Last synced {time.ToLocalTime():g}" : "Awaiting first sync"));
        var row = new W.WrapPanel();
        body.Children.Add(row);
        var color = ActionButton(row, "Color", () =>
        {
            using var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                _ = AccountAction(() => Cloud.Select(c.Key, true, $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}"));
        });
        if (c.Color is { Length: 7 } hex && hex[0] == '#' && hex.Skip(1).All(Uri.IsHexDigit))
        {
            color.BorderBrush = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(hex)!;
            color.BorderThickness = new(5, 1, 1, 1);
        }
        if (c.Available && c.Writable && !primary)
            ActionButton(row, "Make default", () => _ = AccountAction(() => Cloud.Default(c.Key)));
        foreach (var link in _subscriptions.Where(x => x.IsEnabled &&
            (string.Equals(x.Name?.Trim(), c.Name.Trim(), StringComparison.OrdinalIgnoreCase) ||
            ContainsId(x.Url, c.Id))))
        {
            body.Children.Add(Note($"Possible duplicate iCal subscription · {link.Name}"));
            ActionButton(body, "Pause iCal link on Save", () =>
            {
                link.IsEnabled = false;
                SubscriptionsListBox.Items.Refresh();
                SetStatus("Click Save to pause the link. You can enable it again later.");
                DrawAccounts();
            });
        }
        foreach (var change in c.Changes)
        {
            var remote = c.Events.FirstOrDefault(x => x.Id == change.Item.Id);
            var compare = change.Status == Delivery.Conflict && remote != null ?
                $"\nProvider copy · {remote.Title} · {When(remote)}" : "";
            body.Children.Add(Note($"{change.Status} · {change.Kind} · {change.Item.Title} · {When(change.Item)}{compare}"));
            if (change.Status == Delivery.Sending) continue;
            ActionButton(body, "Review queued change", () =>
            {
                var item = change.Item;
                if (Confirm($"{item.Title}\n{When(item)}\n{item.Place}\n{item.Description}\n" +
                    $"{string.Join(", ", item.Guests)}\n\nCheck the provider first. Discard this local change and refresh? " +
                    "This cannot undo requests already received by the provider."))
                    _ = AccountAction(async () => { await Cloud.Discard(c.Key, change.Key); Cloud.Refresh(true); });
            });
        }
    }
}
