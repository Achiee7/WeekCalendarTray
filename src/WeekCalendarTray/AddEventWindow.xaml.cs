using System.Globalization;
using System.Windows;

namespace WeekCalendarTray;

public partial class AddEventWindow : Window
{
    internal string? Target => Destination.SelectedIndex > 0 ? _targets[Destination.SelectedIndex - 1].Calendar.Key : null;
    internal Change? Mutation { get; private set; }
    internal bool OpenSeries { get; private set; }
    private readonly List<(ConnectedAccount Account, RemoteCalendar Calendar)> _targets;
    private readonly Appointment? _original;
    private readonly bool _master;

    internal AddEventWindow(DateOnly selectedDate) : this(selectedDate, new CloudState()) { }

    internal AddEventWindow(DateOnly selectedDate, CloudState state, string? key = null, Appointment? original = null, bool master = false)
    {
        _original = original;
        _master = master;
        _targets = state.Sources.Where(x => x.Calendar is { Available: true, Selected: true }
            && (x.Calendar.Writable || x.Calendar.Key == key)).ToList();
        InitializeComponent();
        EventDateTextBox.Text = selectedDate
            .ToDateTime(TimeOnly.MinValue)
            .ToString("d", CultureInfo.CurrentCulture);
        MaxHeight = Math.Max(250, SystemParameters.WorkArea.Height - 28);
        Destination.Items.Add("Local · this PC only");
        foreach (var (account, calendar) in _targets) Destination.Items.Add($"{calendar.Name} · {account.Label}");
        var target = original == null ? state.DefaultCalendar : key;
        var index = _targets.FindIndex(x => x.Calendar.Key == target);
        if (original != null && key != null && index < 0) throw new InvalidOperationException();
        Frequency.ItemsSource = Enum.GetValues<Repeat>().Where(x => x != Repeat.Custom || original?.Repeats == x);
        Frequency.SelectedItem = original?.Repeats ?? Repeat.None;
        Destination.SelectedIndex = index + 1;
        Destination.IsEnabled = original == null;
        if (original is { } a)
        {
            Heading.Text = master ? "Edit entire series" : a.Series == null ? "Edit event" : "Edit this occurrence";
            var start = a.AllDay ? a.Start.Date : a.Start.LocalDateTime;
            var end = a.AllDay ? a.End.Date.AddDays(-1) : a.End.LocalDateTime;
            EventDateTextBox.Text = start.ToString("d");
            EndDateTextBox.Text = end.Date == start.Date ? "" : end.ToString("d");
            AllDayCheckBox.IsChecked = a.AllDay;
            StartTimeTextBox.Text = start.ToString("HH:mm");
            EndTimeTextBox.Text = end.ToString("HH:mm");
            TitleTextBox.Text = a.Title;
            LocationTextBox.Text = a.Place;
            DescriptionTextBox.Text = a.Description;
            GuestsBox.Text = string.Join(", ", a.Guests);
            GuestsBox.IsReadOnly = a.HiddenGuests;
            ReminderBox.Text = a.Reminder?.ToString();
            Frequency.IsEnabled = a.Series == null && a.Repeats != Repeat.Custom;
            if (a.Repeats == Repeat.Custom)
            {
                TimeGrid.IsEnabled = EventDateTextBox.IsEnabled = EndDateTextBox.IsEnabled = AllDayCheckBox.IsEnabled = false;
                StatusText.Text = "Custom schedule preserved. Change its dates at the provider.";
            }
            if (a.Online) DescriptionTextBox.IsReadOnly = true;
            CountBox.Text = a.Count?.ToString() ?? "10";
            var canWrite = key == null || (_targets[index].Calendar.Writable && !a.ReadOnly);
            if (canWrite && a.Series != null) SeriesButton.Visibility = Visibility.Visible;
            if (key != null && canWrite && a.Own) DeleteButton.Visibility = Visibility.Visible;
            if (!canWrite || !a.Own)
            {
                Fields.IsEnabled = false;
                SaveButton.Visibility = Visibility.Collapsed;
                Heading.Text = a.Own ? "View event" : "Invitation";
                StatusText.Text = canWrite ? $"Response · {a.Reply}" : "Read-only event";
                if (canWrite && (_targets[index].Account.Provider != Service.Google || a.Self != null))
                    Responses.Visibility = Visibility.Visible;
            }
        }
        TitleTextBox.Focus();
    }

    internal LocalCalendarEvent? CreatedEvent { get; private set; }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var title = TitleTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            StatusText.Text = "Enter an event title.";
            return;
        }

        if (!DateTime.TryParse(EventDateTextBox.Text, CultureInfo.CurrentCulture, DateTimeStyles.None, out var selectedDateTime))
        {
            StatusText.Text = "Use a valid date.";
            return;
        }

        var date = DateOnly.FromDateTime(selectedDateTime);
        if (date.Year is < 2 or > 9998)
        {
            StatusText.Text = "Choose a date between years 2 and 9998.";
            return;
        }

        var last = date;
        if (!string.IsNullOrWhiteSpace(EndDateTextBox.Text) &&
            (!DateOnly.TryParse(EndDateTextBox.Text, out last) || last.Year > 9998 || last < date))
        { StatusText.Text = "Choose a valid last day on or after the first day."; return; }
        var isAllDay = AllDayCheckBox.IsChecked == true;
        var start = CreateDateTimeOffset(date, TimeOnly.MinValue);
        var end = CreateDateTimeOffset(last.AddDays(1), TimeOnly.MinValue);

        if (!isAllDay)
        {
            if (!TryParseTime(StartTimeTextBox.Text, out var startTime)
                || !TryParseTime(EndTimeTextBox.Text, out var endTime))
            {
                StatusText.Text = "Use a valid start and end time, for example 09:00.";
                return;
            }

            if (TimeZoneInfo.Local.IsInvalidTime(date.ToDateTime(startTime))
                || TimeZoneInfo.Local.IsInvalidTime(last.ToDateTime(endTime)))
            {
                StatusText.Text = "That time is skipped when the clocks change. Choose another time.";
                return;
            }

            start = CreateDateTimeOffset(date, startTime);
            end = CreateDateTimeOffset(last, endTime);
            if (_original is { AllDay: false } old)
            {
                if (SameMinute(old.Start, start)) start = old.Start;
                if (SameMinute(old.End, end)) end = old.End;
            }
            if (end <= start)
            {
                StatusText.Text = "End time must be after the start time.";
                return;
            }
        }

        if (Target != null)
        {
            var guests = GuestsBox.Text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (guests.Any(x => !System.Net.Mail.MailAddress.TryCreate(x, out var address) || address.Address != x))
            { StatusText.Text = "Use email addresses only, separated by commas."; return; }
            int? reminder = null;
            if (!string.IsNullOrWhiteSpace(ReminderBox.Text))
            {
                if (!int.TryParse(ReminderBox.Text, out var value) || value is < 0 or > 40320)
                { StatusText.Text = "Enter 0 to 40320 minutes, or leave the alert empty."; return; }
                reminder = value;
            }
            var repeat = (Repeat)Frequency.SelectedItem;
            int? count = repeat == Repeat.Custom ? _original?.Count : null;
            if (repeat is not (Repeat.None or Repeat.Custom))
            {
                if (!int.TryParse(CountBox.Text, out var total) || total is < 2 or > 999)
                { StatusText.Text = "Choose 2 to 999 occurrences."; return; }
                count = total;
            }
            var a = _original ?? new Appointment { Id = Guid.NewGuid().ToString("N") };
            if (isAllDay)
            {
                start = new DateTimeOffset(start.Date, TimeSpan.Zero);
                end = new DateTimeOffset(end.Date, TimeSpan.Zero);
            }
            if (_original?.Online == true && DescriptionTextBox.Text != (_original.Description ?? ""))
            { StatusText.Text = "Edit online meeting notes at the provider to preserve meeting details."; return; }
            Submit(_original == null ? ChangeKind.Create : ChangeKind.Update, a with
            {
                Title = title, Start = start, End = end, AllDay = isAllDay,
                Place = LocationTextBox.Text == (a.Place ?? "") ? a.Place : Clean(LocationTextBox.Text),
                Description = DescriptionTextBox.Text == (a.Description ?? "") ? a.Description : Clean(DescriptionTextBox.Text),
                Guests = guests, Repeats = repeat, Count = count, Reminder = reminder,
                Online = OnlineBox.IsChecked == true && OnlineBox.Visibility == Visibility.Visible
            });
            return;
        }

        CreatedEvent = new LocalCalendarEvent
        {
            Id = _original?.Id ?? Guid.NewGuid().ToString("N"),
            Title = title,
            Start = start,
            End = end,
            IsAllDay = isAllDay,
            Location = Clean(LocationTextBox.Text),
            Description = Clean(DescriptionTextBox.Text)
        };

        DialogResult = true;
        Close();
    }

    private static bool SameMinute(DateTimeOffset a, DateTimeOffset b) =>
        a.LocalDateTime.ToString("yyyyMMddHHmm") == b.LocalDateTime.ToString("yyyyMMddHHmm");

    private void Destination_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (RemoteFields == null) return;
        RemoteFields.Visibility = Target == null ? Visibility.Collapsed : Visibility.Visible;
        if (Target == null) return;
        var (account, calendar) = _targets[Destination.SelectedIndex - 1];
        OnlineBox.Content = account.Provider == Service.Google ? "Google Meet" : "Microsoft Teams";
        OnlineBox.IsChecked = _original?.Online == true;
        OnlineBox.IsEnabled = _original?.Online != true;
        OnlineBox.Visibility = calendar.Meetings || _original?.Online == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Frequency_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (CountBox != null) CountBox.IsEnabled = Frequency.SelectedItem is Repeat r && r is not (Repeat.None or Repeat.Custom);
    }

    private void Series_Click(object sender, RoutedEventArgs e)
    {
        OpenSeries = true;
        DialogResult = true;
    }

    private void Delete_Click(object sender, RoutedEventArgs e) => Submit(ChangeKind.Delete, _original!);
    private void Reply_Click(object sender, RoutedEventArgs e) =>
        Submit(Enum.Parse<ChangeKind>((string)((FrameworkElement)sender).Tag), _original!);

    private void Submit(ChangeKind kind, Appointment item)
    {
        bool people = item.HasPeople || _original?.HasPeople == true;
        if (people || kind == ChangeKind.Delete || _master)
        {
            var audience = item.Guests.Union(_original?.Guests ?? []).Take(10);
            var prompt = $"{kind} “{item.Title}”{(_master ? " for the entire series" : "")}?";
            if (people) prompt += "\n\nThis may send invitations, updates, replies or cancellations to other people.\n" +
                string.Join(", ", audience);
            if (System.Windows.MessageBox.Show(this, prompt, "Confirm calendar change", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        }
        Mutation = new(kind, item, _original, people);
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Window_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void AllDayCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (TimeGrid is null)
        {
            return;
        }

        TimeGrid.IsEnabled = AllDayCheckBox.IsChecked != true;
    }

    private static DateTimeOffset CreateDateTimeOffset(DateOnly date, TimeOnly time)
    {
        var dateTime = date.ToDateTime(time);
        return new DateTimeOffset(dateTime, TimeZoneInfo.Local.GetUtcOffset(dateTime));
    }

    private static bool TryParseTime(string value, out TimeOnly time)
    {
        return TimeOnly.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.None, out time);
    }

    private static string? Clean(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
