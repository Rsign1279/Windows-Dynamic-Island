using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace Island.App.Controls;

public static class Toggle
{
    private static (bool HighContrast, ControlTemplate Template)? s_template;

    /// <summary>On/off switch, 40 DIPs wide. Off is an outline with a gray knob; on is solid white with a black knob.</summary>
    public static ToggleSwitch Create(string name, bool isOn, Action<bool> changed)
    {
        if (s_template is not { } cached || cached.HighContrast != Tokens.HighContrast)
            s_template = cached = (Tokens.HighContrast, (ControlTemplate)XamlReader.Load(TemplateXaml()));
        var t = new ToggleSwitch
        {
            Template = cached.Template,
            IsOn = isOn,
            MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Ui.FocusRing(t);
        t.FocusVisualMargin = new Thickness(-4, 1, -4, 1);
        AutomationProperties.SetName(t, name);
        t.IsEnabledChanged += (_, _) => t.Opacity = t.IsEnabled ? 1 : Tokens.DisabledOpacity;
        t.Toggled += (_, _) => changed(t.IsOn);
        return t;
    }

    /// <summary>
    /// WinUI's own template, reduced to the track and the knob, with the colors written into it. WinUI's version animates
    /// Stroke and Fill to theme resources even at rest. When a switch leaves the tree, such a resource can be gone while
    /// the animation still runs. WinUI then fails with "Invalid attribute value Unknown for property Stroke" and never
    /// draws another frame. Do not put {ThemeResource} into a storyboard here.
    /// </summary>
    private static string TemplateXaml()
    {
        const string fast = "0:0:0.083", ease = "0,0,0,1";
        string Knob(double width, double height) => string.Concat(new[] { "KnobOn", "KnobOff" }.SelectMany(knob => new[] { ("Width", width), ("Height", height) }.Select(size => $"""
            <DoubleAnimationUsingKeyFrames Storyboard.TargetName="{knob}" Storyboard.TargetProperty="{size.Item1}" EnableDependentAnimation="True">
              <SplineDoubleKeyFrame KeyTime="{fast}" KeySpline="{ease}" Value="{size.Item2}" />
            </DoubleAnimationUsingKeyFrames>
            """)));
        string Show(bool on, string time) => string.Concat(new[] { ("SwitchKnobBounds", on), ("KnobOn", on), ("TrackOff", !on), ("KnobOff", !on) }.Select(part => $"""
            <DoubleAnimationUsingKeyFrames Storyboard.TargetName="{part.Item1}" Storyboard.TargetProperty="Opacity">
              <LinearDoubleKeyFrame KeyTime="{time}" Value="{(part.Item2 ? 1 : 0)}" />
            </DoubleAnimationUsingKeyFrames>
            """));
        string Glide(string from, string to, string offset, string more = "") => $$"""
            <VisualTransition From="{{from}}" To="{{to}}" GeneratedDuration="0">
              <Storyboard>
                <RepositionThemeAnimation TargetName="SwitchKnob" FromHorizontalOffset="{Binding RelativeSource={RelativeSource TemplatedParent}, Path=TemplateSettings.{{offset}}}" />
                {{more}}
              </Storyboard>
            </VisualTransition>
            """;
        return $$"""
            <ControlTemplate TargetType="ToggleSwitch" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <Grid Width="40" Height="40" Background="Transparent">
                <VisualStateManager.VisualStateGroups>
                  <VisualStateGroup x:Name="CommonStates">
                    <VisualState x:Name="Normal"><Storyboard>{{Knob(12, 12)}}</Storyboard></VisualState>
                    <VisualState x:Name="PointerOver">
                      <VisualState.Setters>
                        <Setter Target="TrackOff.Stroke" Value="{{Tokens.TextSecondary}}" />
                        <Setter Target="TrackOff.Fill" Value="{{Tokens.FillPressed}}" />
                        <Setter Target="KnobOff.Fill" Value="{{Tokens.TextPrimary}}" />
                      </VisualState.Setters>
                      <Storyboard>{{Knob(14, 14)}}</Storyboard>
                    </VisualState>
                    <VisualState x:Name="Pressed">
                      <VisualState.Setters>
                        <Setter Target="TrackOff.Stroke" Value="{{Tokens.TextSecondary}}" />
                        <Setter Target="TrackOff.Fill" Value="{{Tokens.FillHover}}" />
                        <Setter Target="KnobOff.Fill" Value="{{Tokens.TextPrimary}}" />
                        <Setter Target="SwitchKnobBounds.Fill" Value="{{Tokens.TextSecondary}}" />
                        <Setter Target="KnobOn.HorizontalAlignment" Value="Right" />
                        <Setter Target="KnobOn.Margin" Value="0,0,3,0" />
                        <Setter Target="KnobOff.HorizontalAlignment" Value="Left" />
                        <Setter Target="KnobOff.Margin" Value="3,0,0,0" />
                      </VisualState.Setters>
                      <Storyboard>{{Knob(17, 14)}}</Storyboard>
                    </VisualState>
                    <VisualState x:Name="Disabled" />
                  </VisualStateGroup>
                  <VisualStateGroup x:Name="ToggleStates">
                    <VisualStateGroup.Transitions>
                      {{Glide("Dragging", "On", "KnobCurrentToOnOffset", Show(true, fast))}}
                      {{Glide("Dragging", "Off", "KnobCurrentToOffOffset", Show(false, fast))}}
                      {{Glide("On", "Off", "KnobOnToOffOffset", Show(false, fast))}}
                      {{Glide("Off", "On", "KnobOffToOnOffset", Show(true, fast))}}
                      <VisualTransition From="On" To="Dragging" GeneratedDuration="0"><Storyboard>{{Show(true, "0")}}</Storyboard></VisualTransition>
                    </VisualStateGroup.Transitions>
                    <VisualState x:Name="Dragging" />
                    <VisualState x:Name="Off" />
                    <VisualState x:Name="On">
                      <Storyboard>
                        <DoubleAnimation Storyboard.TargetName="KnobTranslateTransform" Storyboard.TargetProperty="X" To="20" Duration="0" />
                        {{Show(true, fast)}}
                      </Storyboard>
                    </VisualState>
                  </VisualStateGroup>
                </VisualStateManager.VisualStateGroups>
                <Rectangle x:Name="TrackOff" Width="40" Height="20" RadiusX="10" RadiusY="10" Fill="{{Tokens.Surface}}" Stroke="{{Tokens.Outline}}" StrokeThickness="1" />
                <Rectangle x:Name="SwitchKnobBounds" Width="40" Height="20" RadiusX="10" RadiusY="10" Fill="{{Tokens.Selected}}" Opacity="0" />
                <Grid x:Name="SwitchKnob" Width="20" Height="20" HorizontalAlignment="Left">
                  <Rectangle x:Name="KnobOn" Width="12" Height="12" RadiusX="7" RadiusY="7" Fill="{{Tokens.OnSelected}}" Opacity="0" HorizontalAlignment="Center" Margin="0,0,1,0" />
                  <Rectangle x:Name="KnobOff" Width="12" Height="12" RadiusX="7" RadiusY="7" Fill="{{Tokens.TextSecondary}}" HorizontalAlignment="Center" Margin="-1,0,0,0" />
                  <Grid.RenderTransform><TranslateTransform x:Name="KnobTranslateTransform" /></Grid.RenderTransform>
                </Grid>
                <Thumb x:Name="SwitchThumb" AutomationProperties.AccessibilityView="Raw">
                  <Thumb.Template><ControlTemplate TargetType="Thumb"><Rectangle Fill="Transparent" /></ControlTemplate></Thumb.Template>
                </Thumb>
              </Grid>
            </ControlTemplate>
            """;
    }
}
