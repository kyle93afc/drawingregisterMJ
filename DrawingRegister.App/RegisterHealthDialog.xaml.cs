using System;
using System.IO;
using System.Windows;
using DrawingRegister.App.Models;
using DrawingRegister.App.Services;
using MessageBox = System.Windows.MessageBox;

namespace DrawingRegister.App;

public partial class RegisterHealthDialog : Window
{
    private readonly ProjectManager _project;

    public bool Changed { get; private set; }

    public RegisterHealthDialog(ProjectManager project)
    {
        InitializeComponent();
        _project = project;
        Reload();
    }

    private void Reload()
    {
        var problems = RegisterHealth.Check(_project, DateTime.Today);
        ProblemList.ItemsSource = problems;
        AllClearText.Visibility = problems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FixButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not RegisterProblem problem)
            return;
        try
        {
            RegisterHealth.Fix(_project, problem);
            Changed = true;
            StatusText.Text = problem.Kind == RegisterProblemKind.NoTransmittal
                ? $"Transmittal saved in '{Path.GetFileName(problem.Folder)}'."
                : "Duplicates removed and the register saved.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"That couldn't be fixed automatically.\n\n{ex.Message}", "Register Problems",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        Reload();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => DialogResult = Changed;

    private void Header_DragMove(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ChangedButton == System.Windows.Input.MouseButton.Left) DragMove();
    }
}
