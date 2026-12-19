// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Markup;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Adaptive visual states (<see cref="Adaptive"/>): window-size and bound triggers on WPF's visual states, setters
/// applied and restored, precedence, control templates, the short form.
/// </summary>
public sealed class AdaptiveTests : ModernTest
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:m=\"urn:wpf-nt:modern\"";

    private sealed class Model : INotifyPropertyChanged
    {
        private bool _editing;
        private string _title = "Bound";

        public event PropertyChangedEventHandler PropertyChanged;

        public bool Editing
        {
            get => _editing;
            set { _editing = value; Raise(); }
        }

        public string Title
        {
            get => _title;
            set { _title = value; Raise(); }
        }

        private void Raise([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private (Window Window, HeadlessWindow Headless) Show(FrameworkElement content, double width, double height = 400, object dataContext = null)
    {
        var window = new Window { Width = width, Height = height, Left = 40, Top = 40, WindowStyle = WindowStyle.None, Content = content, DataContext = dataContext };
        window.Show();
        HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        DoEvents();
        return (window, headless);
    }

    private static void Resize(Window window, double width, double height = double.NaN)
    {
        window.Width = width;
        if (!double.IsNaN(height))
        {
            window.Height = height;
        }

        DoEvents();
    }

    private static string Current(FrameworkElement root, int group = 0) =>
        ((VisualStateGroup)VisualStateManager.GetVisualStateGroups(root)[group]).CurrentState?.Name;

    private const string Page = """
        <Grid {0} x:Name="Root">
          <Grid.ColumnDefinitions>
            <ColumnDefinition x:Name="Col" Width="*" />
            <ColumnDefinition Width="*" />
          </Grid.ColumnDefinitions>
          <VisualStateManager.VisualStateGroups>
            <VisualStateGroup x:Name="Layout">
              <VisualState x:Name="Narrow">
                <m:Adaptive.StateTriggers><m:AdaptiveTrigger MinWindowWidth="0" /></m:Adaptive.StateTriggers>
              </VisualState>
              <VisualState x:Name="Wide">
                <m:Adaptive.StateTriggers><m:AdaptiveTrigger MinWindowWidth="720" /></m:Adaptive.StateTriggers>
                <m:Adaptive.Setters>
                  <m:StateSetter Target="Rail.Visibility" Value="Visible" />
                  <m:StateSetter Target="Content.(Grid.Column)" Value="1" />
                  <m:StateSetter Target="Col.Width" Value="2*" />
                  <m:StateSetter Target="Title.Text" Value="Wide" />
                </m:Adaptive.Setters>
              </VisualState>
              <VisualState x:Name="Tall">
                <m:Adaptive.StateTriggers><m:AdaptiveTrigger MinWindowWidth="720" MinWindowHeight="700" /></m:Adaptive.StateTriggers>
                <m:Adaptive.Setters><m:StateSetter Target="Title.Text" Value="Tall" /></m:Adaptive.Setters>
              </VisualState>
              <VisualState x:Name="Editing">
                <m:Adaptive.StateTriggers><m:StateTrigger IsActive="{{Binding Editing}}" /></m:Adaptive.StateTriggers>
                <m:Adaptive.Setters><m:StateSetter Target="Title.Text" Value="Editing" /></m:Adaptive.Setters>
              </VisualState>
            </VisualStateGroup>
            <VisualStateGroup x:Name="Animated">
              <VisualState x:Name="Faded">
                <m:Adaptive.StateTriggers><m:AdaptiveTrigger MinWindowWidth="720" /></m:Adaptive.StateTriggers>
                <Storyboard><DoubleAnimation Storyboard.TargetName="Rail" Storyboard.TargetProperty="Opacity" To="0.5" Duration="0" /></Storyboard>
              </VisualState>
            </VisualStateGroup>
          </VisualStateManager.VisualStateGroups>
          <Border x:Name="Rail" Visibility="Collapsed" />
          <Border x:Name="Content" />
          <TextBlock x:Name="Title" Text="{{Binding Title}}" />
        </Grid>
        """;

    private static Grid Parse(string xaml) => (Grid)XamlReader.Parse(string.Format(xaml, Ns));

    [Test]
    public void WindowWidth_SelectsTheState_AppliesAndRestoresSetters()
    {
        Grid root = Parse(Page);
        var model = new Model();
        (Window window, _) = Show(root, 500, 400, model);
        try
        {
            var rail = (Border)root.FindName("Rail");
            var content = (Border)root.FindName("Content");
            var col = (ColumnDefinition)root.FindName("Col");
            var title = (TextBlock)root.FindName("Title");
            Equal("Narrow", Current(root));
            Equal(Visibility.Collapsed, rail.Visibility);
            Equal("Bound", title.Text);

            Resize(window, 900);
            Equal("Wide", Current(root));
            Equal(Visibility.Visible, rail.Visibility);
            Equal(1, Grid.GetColumn(content));
            Equal(new GridLength(2, GridUnitType.Star), col.Width);
            Equal("Wide", title.Text);
            Equal("Faded", Current(root, 1));
            Near(0.5, rail.Opacity, 0.001); // the state's storyboard runs too

            Resize(window, 500);
            Equal("Narrow", Current(root));
            Equal(Visibility.Collapsed, rail.Visibility); // the local value again
            Equal(DependencyProperty.UnsetValue, content.ReadLocalValue(Grid.ColumnProperty)); // cleared: it was not set
            Equal(new GridLength(1, GridUnitType.Star), col.Width);
            Equal("Bound", title.Text); // the binding again: it follows the model
            model.Title = "Changed";
            DoEvents();
            Equal("Changed", title.Text);
        }
        finally
        {
            window.Close();
            CloseWindows();
        }
    }

    [Test]
    public void Precedence_HeightAndBoundTriggers()
    {
        Grid root = Parse(Page);
        var model = new Model();
        (Window window, _) = Show(root, 900, 400, model);
        try
        {
            var title = (TextBlock)root.FindName("Title");
            Equal("Wide", Current(root));
            Resize(window, 900, 760);
            Equal("Tall", Current(root)); // same width minimum, a height minimum too: higher precedence
            Equal("Tall", title.Text);

            model.Editing = true; // a bound trigger beats the adaptive ones
            DoEvents();
            Equal("Editing", Current(root));
            Equal("Editing", title.Text);
            model.Editing = false;
            DoEvents();
            Equal("Tall", Current(root));
            Equal("Tall", title.Text);
        }
        finally
        {
            window.Close();
            CloseWindows();
        }
    }

    [Test]
    public void ControlTemplate_StatesOnTheTemplateRoot()
    {
        const string xaml = """
            <Grid {0}>
              <ContentControl x:Name="Host" Content="x">
                <ContentControl.Template>
                  <ControlTemplate TargetType="ContentControl">
                    <Border x:Name="Frame" Padding="1">
                      <VisualStateManager.VisualStateGroups>
                        <VisualStateGroup>
                          <VisualState x:Name="Small">
                            <m:Adaptive.StateTriggers><m:AdaptiveTrigger /></m:Adaptive.StateTriggers>
                          </VisualState>
                          <VisualState x:Name="Large">
                            <m:Adaptive.StateTriggers><m:AdaptiveTrigger MinWindowWidth="600" /></m:Adaptive.StateTriggers>
                            <m:Adaptive.Setters><m:StateSetter Target="Frame.Padding" Value="24,8" /></m:Adaptive.Setters>
                          </VisualState>
                        </VisualStateGroup>
                      </VisualStateManager.VisualStateGroups>
                      <ContentPresenter />
                    </Border>
                  </ControlTemplate>
                </ContentControl.Template>
              </ContentControl>
            </Grid>
            """;
        Grid root = Parse(xaml);
        (Window window, _) = Show(root, 400);
        try
        {
            var host = (ContentControl)root.FindName("Host");
            var frame = (Border)host.Template.FindName("Frame", host);
            Equal(new Thickness(1), frame.Padding);
            Resize(window, 700);
            Equal(new Thickness(24, 8, 24, 8), frame.Padding);
            Resize(window, 400);
            Equal(new Thickness(1), frame.Padding);
        }
        finally
        {
            window.Close();
            CloseWindows();
        }
    }

    [Test]
    public void ShortForm_GoesToTheStateOfTheWidth()
    {
        const string xaml = """
            <Grid {0} m:Adaptive.MinWidths="0,600,1024" m:Adaptive.States="Narrow,Medium,Wide">
              <VisualStateManager.VisualStateGroups>
                <VisualStateGroup>
                  <VisualState x:Name="Narrow" />
                  <VisualState x:Name="Medium" />
                  <VisualState x:Name="Wide" />
                </VisualStateGroup>
              </VisualStateManager.VisualStateGroups>
            </Grid>
            """;
        Grid root = Parse(xaml);
        (Window window, _) = Show(root, 500);
        try
        {
            Equal("Narrow", Current(root));
            Resize(window, 700);
            Equal("Medium", Current(root));
            Resize(window, 1100);
            Equal("Wide", Current(root));
        }
        finally
        {
            window.Close();
            CloseWindows();
        }
    }

    [Test]
    public void Reload_AndNoQualifyingState_RestoreTheOriginalValues()
    {
        const string xaml = """
            <Grid {0}>
              <VisualStateManager.VisualStateGroups>
                <VisualStateGroup>
                  <VisualState x:Name="Wide">
                    <m:Adaptive.StateTriggers><m:AdaptiveTrigger MinWindowWidth="720" /></m:Adaptive.StateTriggers>
                    <m:Adaptive.Setters><m:StateSetter Target="Label.Text" Value="Wide" /></m:Adaptive.Setters>
                  </VisualState>
                </VisualStateGroup>
              </VisualStateManager.VisualStateGroups>
              <TextBlock x:Name="Label" Text="Original" />
            </Grid>
            """;
        Grid root = Parse(xaml);
        var label = (TextBlock)root.FindName("Label");
        (Window window, _) = Show(root, 500);
        try
        {
            Equal("Original", label.Text); // no state qualifies
            Resize(window, 900);
            Equal("Wide", label.Text);

            window.Content = null; // unloaded: restored
            DoEvents();
            Equal("Original", label.Text);
            window.Content = root; // loaded again: applied again
            DoEvents();
            Equal("Wide", label.Text);

            Resize(window, 500); // no state qualifies any more: the original value
            Equal("Original", label.Text);
        }
        finally
        {
            window.Close();
            CloseWindows();
        }
    }

    [Test]
    public void Target_Parses()
    {
        StateSetterTarget a = StateSetterTarget.Parse("Rail.Visibility");
        Equal("Rail", a.ElementName);
        Equal("Visibility", a.PropertyName);
        Equal(null, a.OwnerType);
        StateSetterTarget b = StateSetterTarget.Parse("Content.(Grid.Row)");
        Equal("Content", b.ElementName);
        Equal(typeof(Grid), b.OwnerType);
        Equal("Row", b.PropertyName);
        StateSetterTarget c = StateSetterTarget.Parse("Opacity");
        Equal(null, c.ElementName);
        True(Throws<FormatException>(() => StateSetterTarget.Parse("Content.(Nope.Row)")) is not null);
    }
}
