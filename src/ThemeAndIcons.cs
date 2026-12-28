using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MediaForge
{
    public enum IconKind
    {
        Photo,
        Video,
        Folder,
        Plus,
        Play,
        Pause,
        Stop,
        Eye,
        Trash,
        Bolt,
        Sliders,
        Check,
        Warning,
        External,
        Sparkle
    }

    public static class Theme
    {
        public static readonly SolidColorBrush Bg = FreezeBrush("#0B0F17");
        public static readonly SolidColorBrush Surface = FreezeBrush("#131926");
        public static readonly SolidColorBrush Elevated = FreezeBrush("#1C2436");
        public static readonly SolidColorBrush Hover = FreezeBrush("#243049");
        public static readonly SolidColorBrush Border = FreezeBrush("#253047");
        public static readonly SolidColorBrush Primary = FreezeBrush("#3B82F6");
        public static readonly SolidColorBrush PrimaryHover = FreezeBrush("#2563EB");
        public static readonly SolidColorBrush AccentSoft = FreezeBrush("#172542");
        public static readonly SolidColorBrush Success = FreezeBrush("#10B981");
        public static readonly SolidColorBrush SuccessSoft = FreezeBrush("#0F2E26");
        public static readonly SolidColorBrush Warning = FreezeBrush("#F59E0B");
        public static readonly SolidColorBrush WarningSoft = FreezeBrush("#332611");
        public static readonly SolidColorBrush Danger = FreezeBrush("#EF4444");
        public static readonly SolidColorBrush DangerSoft = FreezeBrush("#35181D");
        public static readonly SolidColorBrush TextPrimary = FreezeBrush("#F8FAFC");
        public static readonly SolidColorBrush TextSecondary = FreezeBrush("#CBD5E1");
        public static readonly SolidColorBrush TextMuted = FreezeBrush("#94A3B8");

        public static SolidColorBrush FreezeBrush(string hex)
        {
            SolidColorBrush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public static void ApplyDarkTheme(Application app)
        {
            string xaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">

    <SolidColorBrush x:Key=""BgBrush"" Color=""#0B0F17""/>
    <SolidColorBrush x:Key=""SurfaceBrush"" Color=""#131926""/>
    <SolidColorBrush x:Key=""ElevatedBrush"" Color=""#1C2436""/>
    <SolidColorBrush x:Key=""HoverBrush"" Color=""#243049""/>
    <SolidColorBrush x:Key=""BorderBrushDark"" Color=""#253047""/>
    <SolidColorBrush x:Key=""PrimaryBrush"" Color=""#3B82F6""/>
    <SolidColorBrush x:Key=""PrimaryHoverBrush"" Color=""#2563EB""/>
    <SolidColorBrush x:Key=""SuccessBrush"" Color=""#10B981""/>
    <SolidColorBrush x:Key=""TextPrimaryBrush"" Color=""#F8FAFC""/>
    <SolidColorBrush x:Key=""TextMutedBrush"" Color=""#94A3B8""/>

    <Style TargetType=""ToolTip"">
        <Setter Property=""Background"" Value=""#1C2436""/>
        <Setter Property=""Foreground"" Value=""#F8FAFC""/>
        <Setter Property=""BorderBrush"" Value=""#334155""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""8,5""/>
        <Setter Property=""FontSize"" Value=""11.5""/>
    </Style>

    <Style TargetType=""Button"">
        <Setter Property=""Background"" Value=""#1C2436""/>
        <Setter Property=""Foreground"" Value=""#F8FAFC""/>
        <Setter Property=""BorderBrush"" Value=""#253047""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""11,6""/>
        <Setter Property=""FontFamily"" Value=""Segoe UI""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}""
                            BorderThickness=""{TemplateBinding BorderThickness}""
                            CornerRadius=""6"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#243049""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""#3B4C6E""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Opacity"" Value=""0.88""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter TargetName=""bd"" Property=""Opacity"" Value=""0.42""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""PrimaryButton"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""#3B82F6""/>
        <Setter Property=""Foreground"" Value=""#FFFFFF""/>
        <Setter Property=""BorderBrush"" Value=""#2563EB""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""14,7""/>
        <Setter Property=""FontFamily"" Value=""Segoe UI""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""FontWeight"" Value=""SemiBold""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}""
                            BorderThickness=""{TemplateBinding BorderThickness}""
                            CornerRadius=""7"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#2563EB""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#1D4ED8""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter TargetName=""bd"" Property=""Opacity"" Value=""0.40""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""DangerButton"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""#35181D""/>
        <Setter Property=""Foreground"" Value=""#FCA5A5""/>
        <Setter Property=""BorderBrush"" Value=""#7F1D1D""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""11,6""/>
        <Setter Property=""FontFamily"" Value=""Segoe UI""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}""
                            BorderThickness=""{TemplateBinding BorderThickness}""
                            CornerRadius=""6"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#511C24""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter TargetName=""bd"" Property=""Opacity"" Value=""0.40""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""TextBox"">
        <Setter Property=""Background"" Value=""#0E1420""/>
        <Setter Property=""Foreground"" Value=""#F8FAFC""/>
        <Setter Property=""BorderBrush"" Value=""#253047""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""CaretBrush"" Value=""#3B82F6""/>
        <Setter Property=""Padding"" Value=""7,5""/>
        <Setter Property=""FontFamily"" Value=""Segoe UI""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""TextBox"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}""
                            BorderThickness=""{TemplateBinding BorderThickness}""
                            CornerRadius=""5"">
                        <ScrollViewer x:Name=""PART_ContentHost"" Margin=""2,0""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsFocused"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""#3B82F6""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter TargetName=""bd"" Property=""Opacity"" Value=""0.5""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""CheckBox"">
        <Setter Property=""Foreground"" Value=""#E2E8F0""/>
        <Setter Property=""FontFamily"" Value=""Segoe UI""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Margin"" Value=""0,3,0,3""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""CheckBox"">
                    <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
                        <Border x:Name=""box"" Width=""16"" Height=""16"" CornerRadius=""4""
                                Background=""#0E1420"" BorderBrush=""#334155"" BorderThickness=""1.2""
                                Margin=""0,0,7,0"" VerticalAlignment=""Center"">
                            <Path x:Name=""check"" Data=""M 3,8 L 6.5,11.5 L 13,4.5""
                                  Stroke=""#FFFFFF"" StrokeThickness=""2"" StrokeStartLineCap=""Round""
                                  StrokeEndLineCap=""Round"" Visibility=""Collapsed""/>
                        </Border>
                        <ContentPresenter VerticalAlignment=""Center"" RecognizesAccessKey=""True""/>
                    </StackPanel>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""box"" Property=""Background"" Value=""#3B82F6""/>
                            <Setter TargetName=""box"" Property=""BorderBrush"" Value=""#3B82F6""/>
                            <Setter TargetName=""check"" Property=""Visibility"" Value=""Visible""/>
                        </Trigger>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""box"" Property=""BorderBrush"" Value=""#60A5FA""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.45""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ComboBoxItem"">
        <Setter Property=""Background"" Value=""#131926""/>
        <Setter Property=""Foreground"" Value=""#F8FAFC""/>
        <Setter Property=""Padding"" Value=""8,6""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ComboBoxItem"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsHighlighted"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#243049""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#1E3A5F""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ComboBox"">
        <Setter Property=""Background"" Value=""#0E1420""/>
        <Setter Property=""Foreground"" Value=""#F8FAFC""/>
        <Setter Property=""BorderBrush"" Value=""#253047""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""8,5""/>
        <Setter Property=""FontFamily"" Value=""Segoe UI""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ComboBox"">
                    <Grid>
                        <ToggleButton x:Name=""ToggleButton"" Focusable=""False"" ClickMode=""Press""
                                      IsChecked=""{Binding Path=IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"">
                            <ToggleButton.Template>
                                <ControlTemplate TargetType=""ToggleButton"">
                                    <Border x:Name=""bd"" Background=""#0E1420"" BorderBrush=""#253047""
                                            BorderThickness=""1"" CornerRadius=""5"">
                                        <Grid>
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width=""*""/>
                                                <ColumnDefinition Width=""24""/>
                                            </Grid.ColumnDefinitions>
                                            <Path Grid.Column=""1"" Data=""M 0,0 L 4,4 L 8,0"" Stroke=""#94A3B8""
                                                  StrokeThickness=""1.6"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                                        </Grid>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property=""IsMouseOver"" Value=""True"">
                                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""#3B82F6""/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </ToggleButton.Template>
                        </ToggleButton>
                        <ContentPresenter x:Name=""ContentSite"" IsHitTestVisible=""False""
                                          Content=""{TemplateBinding SelectionBoxItem}""
                                          ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}""
                                          Margin=""8,4,26,4"" VerticalAlignment=""Center"" HorizontalAlignment=""Left""/>
                        <Popup x:Name=""Popup"" Placement=""Bottom"" IsOpen=""{TemplateBinding IsDropDownOpen}""
                               AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Fade"">
                            <Border MinWidth=""{TemplateBinding ActualWidth}"" MaxHeight=""280""
                                    Background=""#131926"" BorderBrush=""#334155"" BorderThickness=""1""
                                    CornerRadius=""6"" Margin=""0,2,0,0"">
                                <ScrollViewer VerticalScrollBarVisibility=""Auto"">
                                    <StackPanel IsItemsHost=""True""/>
                                </ScrollViewer>
                            </Border>
                        </Popup>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ProgressBar"">
        <Setter Property=""Background"" Value=""#0E1420""/>
        <Setter Property=""Foreground"" Value=""#3B82F6""/>
        <Setter Property=""BorderBrush"" Value=""#253047""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Height"" Value=""8""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ProgressBar"">
                    <Grid>
                        <Border x:Name=""PART_Track"" Background=""{TemplateBinding Background}""
                                BorderBrush=""{TemplateBinding BorderBrush}""
                                BorderThickness=""{TemplateBinding BorderThickness}""
                                CornerRadius=""4""/>
                        <Border x:Name=""PART_Indicator"" HorizontalAlignment=""Left""
                                Background=""{TemplateBinding Foreground}"" CornerRadius=""4""/>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""GridViewColumnHeader"">
        <Setter Property=""Background"" Value=""#131926""/>
        <Setter Property=""Foreground"" Value=""#94A3B8""/>
        <Setter Property=""BorderBrush"" Value=""#253047""/>
        <Setter Property=""BorderThickness"" Value=""0,0,0,1""/>
        <Setter Property=""Padding"" Value=""8,7""/>
        <Setter Property=""FontWeight"" Value=""SemiBold""/>
        <Setter Property=""FontSize"" Value=""11.5""/>
        <Setter Property=""HorizontalContentAlignment"" Value=""Left""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""GridViewColumnHeader"">
                    <Border Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}""
                            BorderThickness=""{TemplateBinding BorderThickness}""
                            Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""{TemplateBinding HorizontalContentAlignment}""
                                          VerticalAlignment=""Center""/>
                    </Border>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ListViewItem"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Foreground"" Value=""#F8FAFC""/>
        <Setter Property=""BorderBrush"" Value=""#1C2436""/>
        <Setter Property=""BorderThickness"" Value=""0,0,0,1""/>
        <Setter Property=""Padding"" Value=""2,5""/>
        <Setter Property=""HorizontalContentAlignment"" Value=""Stretch""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ListViewItem"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}""
                            BorderThickness=""{TemplateBinding BorderThickness}""
                            Padding=""{TemplateBinding Padding}"">
                        <GridViewRowPresenter VerticalAlignment=""Center"" SnapsToDevicePixels=""True""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#182235""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#1E3256""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ScrollBar"">
        <Setter Property=""Background"" Value=""#0B0F17""/>
        <Setter Property=""Width"" Value=""8""/>
        <Setter Property=""MinWidth"" Value=""8""/>
    </Style>

</ResourceDictionary>";
            ResourceDictionary dict = (ResourceDictionary)XamlReader.Parse(xaml);
            app.Resources.MergedDictionaries.Add(dict);
        }

        public static void ComputeWorkAreaFit(
            Rect wa,
            double desiredWidth,
            double desiredHeight,
            double minWidth,
            double minHeight,
            out double outWidth,
            out double outHeight,
            out double outLeft,
            out double outTop,
            out double outMinWidth,
            out double outMinHeight)
        {
            double maxW = Math.Max(640.0, wa.Width - 36.0);
            double maxH = Math.Max(460.0, wa.Height - 36.0);

            outMinWidth = Math.Min(minWidth, maxW);
            outMinHeight = Math.Min(minHeight, maxH);
            outWidth = Math.Min(desiredWidth, maxW);
            outHeight = Math.Min(desiredHeight, maxH);
            outLeft = wa.Left + Math.Max(8.0, Math.Floor((wa.Width - outWidth) / 2.0));
            outTop = wa.Top + Math.Max(8.0, Math.Floor((wa.Height - outHeight) / 2.0));
        }

        public static void FitWindowToWorkArea(Window win, double desiredWidth, double desiredHeight, double minWidth, double minHeight)
        {
            double w, h, left, top, mw, mh;
            ComputeWorkAreaFit(SystemParameters.WorkArea, desiredWidth, desiredHeight, minWidth, minHeight, out w, out h, out left, out top, out mw, out mh);

            win.MinWidth = mw;
            win.MinHeight = mh;
            win.Width = w;
            win.Height = h;
            win.WindowStartupLocation = WindowStartupLocation.Manual;
            win.Left = left;
            win.Top = top;

            win.SourceInitialized += delegate
            {
                Rect curWa = SystemParameters.WorkArea;
                double clampW = Math.Max(480.0, curWa.Width - 16.0);
                double clampH = Math.Max(380.0, curWa.Height - 16.0);
                if (win.Width > clampW) win.Width = clampW;
                if (win.Height > clampH) win.Height = clampH;
                if (win.Top < curWa.Top + 4.0) win.Top = curWa.Top + 4.0;
                if (win.Left < curWa.Left + 4.0) win.Left = curWa.Left + 4.0;
                if (win.Top + win.Height > curWa.Bottom - 4.0)
                {
                    win.Top = Math.Max(curWa.Top + 4.0, curWa.Bottom - win.Height - 4.0);
                }
                if (win.Left + win.Width > curWa.Right - 4.0)
                {
                    win.Left = Math.Max(curWa.Left + 4.0, curWa.Right - win.Width - 4.0);
                }
            };
        }

        public static UIElement CreateIcon(IconKind kind, double size, Brush stroke)
        {
            Canvas c = new Canvas();
            c.Width = size;
            c.Height = size;
            double s = size / 16.0;

            if (kind == IconKind.Photo)
            {
                AddRect(c, 2 * s, 2.5 * s, 12 * s, 11 * s, 2 * s, stroke, 1.4);
                AddPath(c, "M 3,11.5 L 6.5,8 L 9,10.5 L 11,8.5 L 13,11.5", s, stroke, 1.3, null);
                AddEllipse(c, 10 * s, 4.5 * s, 2 * s, 2 * s, stroke, 0, stroke);
            }
            else if (kind == IconKind.Video)
            {
                AddRect(c, 1.5 * s, 3 * s, 9.5 * s, 10 * s, 2 * s, stroke, 1.4);
                AddPath(c, "M 11,6.5 L 14.5,4.2 L 14.5,11.8 L 11,9.5 Z", s, stroke, 1.3, null);
            }
            else if (kind == IconKind.Folder)
            {
                AddPath(c, "M 1.5,4 C 1.5,3.2 2.2,2.5 3,2.5 L 6.5,2.5 L 8,4.2 L 13,4.2 C 13.8,4.2 14.5,4.9 14.5,5.7 L 14.5,12.2 C 14.5,13 13.8,13.5 13,13.5 L 3,13.5 C 2.2,13.5 1.5,13 1.5,12.2 Z", s, stroke, 1.4, null);
            }
            else if (kind == IconKind.Plus)
            {
                AddPath(c, "M 8,3 L 8,13 M 3,8 L 13,8", s, stroke, 1.7, null);
            }
            else if (kind == IconKind.Play)
            {
                AddPath(c, "M 4.5,3 L 13,8 L 4.5,13 Z", s, stroke, 1.3, stroke);
            }
            else if (kind == IconKind.Pause)
            {
                AddRect(c, 3.5 * s, 3 * s, 3 * s, 10 * s, 0.8 * s, stroke, 1.2, stroke);
                AddRect(c, 9.5 * s, 3 * s, 3 * s, 10 * s, 0.8 * s, stroke, 1.2, stroke);
            }
            else if (kind == IconKind.Stop)
            {
                AddRect(c, 3.5 * s, 3.5 * s, 9 * s, 9 * s, 1.5 * s, stroke, 1.2, stroke);
            }
            else if (kind == IconKind.Eye)
            {
                AddPath(c, "M 1.5,8 C 3.5,4 12.5,4 14.5,8 C 12.5,12 3.5,12 1.5,8 Z", s, stroke, 1.4, null);
                AddEllipse(c, 6 * s, 6 * s, 4 * s, 4 * s, stroke, 1.3, null);
            }
            else if (kind == IconKind.Trash)
            {
                AddPath(c, "M 3,4.5 L 13,4.5 M 6,4.5 L 6,2.8 L 10,2.8 L 10,4.5 M 4.2,4.5 L 5,13.2 L 11,13.2 L 11.8,4.5", s, stroke, 1.4, null);
            }
            else if (kind == IconKind.Bolt)
            {
                AddPath(c, "M 9,1.5 L 3.5,9 L 8,9 L 7,14.5 L 12.5,7 L 8,7 Z", s, stroke, 1.2, stroke);
            }
            else if (kind == IconKind.Check)
            {
                AddPath(c, "M 3,8.2 L 6.5,11.8 L 13.2,4.2", s, stroke, 1.8, null);
            }
            else if (kind == IconKind.External)
            {
                AddPath(c, "M 9,2.5 L 13.5,2.5 L 13.5,7 M 13.5,2.5 L 7.5,8.5 M 11.5,9.5 L 11.5,13.5 L 2.5,13.5 L 2.5,4.5 L 6.5,4.5", s, stroke, 1.4, null);
            }
            else
            {
                AddPath(c, "M 8,2 L 9.5,6.5 L 14,8 L 9.5,9.5 L 8,14 L 6.5,9.5 L 2,8 L 6.5,6.5 Z", s, stroke, 1.2, stroke);
            }
            return c;
        }

        private static void AddRect(Canvas c, double x, double y, double w, double h, double r, Brush stroke, double thickness)
        {
            AddRect(c, x, y, w, h, r, stroke, thickness, null);
        }

        private static void AddRect(Canvas c, double x, double y, double w, double h, double r, Brush stroke, double thickness, Brush fill)
        {
            Rectangle rect = new Rectangle();
            rect.Width = w;
            rect.Height = h;
            rect.RadiusX = r;
            rect.RadiusY = r;
            rect.Stroke = stroke;
            rect.StrokeThickness = thickness;
            if (fill != null) rect.Fill = fill;
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            c.Children.Add(rect);
        }

        private static void AddEllipse(Canvas c, double x, double y, double w, double h, Brush stroke, double thickness, Brush fill)
        {
            Ellipse el = new Ellipse();
            el.Width = w;
            el.Height = h;
            if (thickness > 0)
            {
                el.Stroke = stroke;
                el.StrokeThickness = thickness;
            }
            if (fill != null) el.Fill = fill;
            Canvas.SetLeft(el, x);
            Canvas.SetTop(el, y);
            c.Children.Add(el);
        }

        private static void AddPath(Canvas c, string data, double scale, Brush stroke, double thickness, Brush fill)
        {
            Path p = new Path();
            p.Data = Geometry.Parse(data);
            p.Stroke = stroke;
            p.StrokeThickness = thickness;
            p.StrokeStartLineCap = PenLineCap.Round;
            p.StrokeEndLineCap = PenLineCap.Round;
            p.StrokeLineJoin = PenLineJoin.Round;
            if (fill != null) p.Fill = fill;
            if (Math.Abs(scale - 1.0) > 0.001)
            {
                p.RenderTransform = new ScaleTransform(scale, scale);
            }
            c.Children.Add(p);
        }
    }
}
