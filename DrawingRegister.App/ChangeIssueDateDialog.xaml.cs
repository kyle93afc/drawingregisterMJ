using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace DrawingRegister.App;

public partial class ChangeIssueDateDialog : Window
{
    private readonly DateTime _currentDate;
    private readonly IReadOnlyList<string> _folders;

    public DateTime NewDate { get; private set; }

    public ChangeIssueDateDialog(DateTime currentDate, IReadOnlyList<string> folders)
    {
        InitializeComponent();
        _currentDate = currentDate.Date;
        _folders = folders;
        SubtitleText.Text = $"Move the {_currentDate:dd/MM/yyyy} issue to another date";
        NewDatePicker.SelectedDate = DateTime.Today == _currentDate ? null : DateTime.Today;
        UpdatePreview();
    }

    private void NewDatePicker_SelectedDateChanged(object? sender, System.Windows.Controls.SelectionChangedEventArgs e) => UpdatePreview();

    private void UpdatePreview()
    {
        var newDate = NewDatePicker.SelectedDate?.Date;
        var stamp = _currentDate.ToString("yyyyMMdd");
        PreviewText.Text = string.Join(Environment.NewLine, _folders.Select(folder =>
        {
            var name = Path.GetFileName(folder);
            return newDate is { } date && name.Contains(stamp)
                ? $"{name}  →  {name.Replace(stamp, date.ToString("yyyyMMdd"))}"
                : name;
        }));
        ChangeButton.IsEnabled = newDate.HasValue && newDate.Value != _currentDate;
    }

    private void ChangeButton_Click(object sender, RoutedEventArgs e)
    {
        NewDate = NewDatePicker.SelectedDate!.Value.Date;
        DialogResult = true;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Header_DragMove(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ChangedButton == System.Windows.Input.MouseButton.Left) DragMove();
    }
}
