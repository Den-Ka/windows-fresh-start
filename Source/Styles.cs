using System;
using System.Windows;
using System.Windows.Markup;

namespace WindowsFreshStart
{
    // Templates of the standard controls in the wizard's own look. They paint with the theme brushes
    // ({DynamicResource Name}, see WindowsTheme), so light, dark and high contrast need no extra code.
    static class Styles
    {
        internal const double Body = 13.333, Small = 11.667, Heading = 14, Title = 26.667, DialogTitle = 20, Status = 12.667;

        const string Header = @"<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">";

        const string Focus = @"
  <Style x:Key=""Focus"">
    <Setter Property=""Control.Template"">
      <Setter.Value>
        <ControlTemplate>
          <Rectangle Margin=""-2"" RadiusX=""5"" RadiusY=""5"" Stroke=""{DynamicResource Text}"" StrokeThickness=""1"" StrokeDashArray=""1 2"" SnapsToDevicePixels=""True""/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>";

        // {0} key attribute, {1} face, {2} hover, {3} pressed, {4} ink, {5} border thickness
        const string ButtonTemplate = @"
  <Style {0} TargetType=""Button"">
    <Setter Property=""Foreground"" Value=""{{DynamicResource {4}}}""/>
    <Setter Property=""Background"" Value=""{{DynamicResource {1}}}""/>
    <Setter Property=""BorderBrush"" Value=""{{DynamicResource ButtonBorder}}""/>
    <Setter Property=""BorderThickness"" Value=""{5}""/>
    <Setter Property=""Padding"" Value=""14,0""/>
    <Setter Property=""MinHeight"" Value=""34""/>
    <Setter Property=""MinWidth"" Value=""36""/>
    <Setter Property=""FontSize"" Value=""13.333""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""FocusVisualStyle"" Value=""{{StaticResource Focus}}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Button"">
          <Border x:Name=""Face"" CornerRadius=""4"" Background=""{{TemplateBinding Background}}"" BorderBrush=""{{TemplateBinding BorderBrush}}""
                  BorderThickness=""{{TemplateBinding BorderThickness}}"" Padding=""{{TemplateBinding Padding}}"" SnapsToDevicePixels=""True"">
            <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center"" RecognizesAccessKey=""False""/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Face"" Property=""Background"" Value=""{{DynamicResource {2}}}""/></Trigger>
            <Trigger Property=""IsPressed"" Value=""True""><Setter TargetName=""Face"" Property=""Background"" Value=""{{DynamicResource {3}}}""/></Trigger>
            <Trigger Property=""IsEnabled"" Value=""False"">
              <Setter TargetName=""Face"" Property=""Background"" Value=""{{DynamicResource ButtonDisabled}}""/>
              <Setter TargetName=""Face"" Property=""BorderThickness"" Value=""1""/>
              <Setter Property=""Foreground"" Value=""{{DynamicResource Muted}}""/>
              <Setter Property=""Cursor"" Value=""Arrow""/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>";

        const string Rest = @"
  <Style TargetType=""CheckBox"">
    <Setter Property=""Foreground"" Value=""{DynamicResource Text}""/>
    <Setter Property=""FontSize"" Value=""13.333""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""FocusVisualStyle"" Value=""{StaticResource Focus}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""CheckBox"">
          <Grid Background=""Transparent"">
            <Grid.ColumnDefinitions><ColumnDefinition Width=""Auto""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
            <Grid Width=""20"" Height=""20"" Margin=""2"" VerticalAlignment=""Center"">
              <Border x:Name=""Box"" CornerRadius=""4"" Background=""{DynamicResource Field}"" BorderBrush=""{DynamicResource Muted}"" BorderThickness=""1.2""/>
              <Path x:Name=""Mark"" Data=""M5.25,10.47 L8.57,13.8 L14.75,6.67"" Stroke=""{DynamicResource OnAccent}"" StrokeThickness=""1.6""
                    StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round"" StrokeLineJoin=""Round"" Visibility=""Collapsed""/>
            </Grid>
            <ContentPresenter x:Name=""Label"" Grid.Column=""1"" Margin=""10,0,0,0"" VerticalAlignment=""Center"" RecognizesAccessKey=""False""/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""Content"" Value=""{x:Null}""><Setter TargetName=""Label"" Property=""Visibility"" Value=""Collapsed""/></Trigger>
            <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Box"" Property=""BorderBrush"" Value=""{DynamicResource Text}""/></Trigger>
            <Trigger Property=""IsChecked"" Value=""True"">
              <Setter TargetName=""Box"" Property=""Background"" Value=""{DynamicResource Accent}""/>
              <Setter TargetName=""Box"" Property=""BorderThickness"" Value=""0""/>
              <Setter TargetName=""Mark"" Property=""Visibility"" Value=""Visible""/>
            </Trigger>
            <Trigger Property=""IsEnabled"" Value=""False"">
              <Setter Property=""Foreground"" Value=""{DynamicResource Muted}""/>
              <Setter Property=""Cursor"" Value=""Arrow""/>
            </Trigger>
            <MultiTrigger>
              <MultiTrigger.Conditions><Condition Property=""IsEnabled"" Value=""False""/><Condition Property=""IsChecked"" Value=""True""/></MultiTrigger.Conditions>
              <Setter TargetName=""Box"" Property=""Background"" Value=""{DynamicResource Muted}""/>
            </MultiTrigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>


  <Style x:Key=""Toggle"" TargetType=""CheckBox"">
    <Setter Property=""Foreground"" Value=""{DynamicResource Text}""/>
    <Setter Property=""FontSize"" Value=""13.333""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""FocusVisualStyle"" Value=""{StaticResource Focus}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""CheckBox"">
          <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" Background=""Transparent"">
            <TextBlock x:Name=""State"" Text=""{DynamicResource ToggleOff}"" Width=""44"" TextAlignment=""Right"" Margin=""0,0,10,0"" VerticalAlignment=""Center""/>
            <Grid Width=""40"" Height=""20"" VerticalAlignment=""Center"">
              <Border x:Name=""Track"" CornerRadius=""10"" Background=""{DynamicResource Field}"" BorderBrush=""{DynamicResource Muted}"" BorderThickness=""1""/>
              <Ellipse x:Name=""Knob"" Width=""12"" Height=""12"" Margin=""4,0"" HorizontalAlignment=""Left"" Fill=""{DynamicResource Muted}""/>
            </Grid>
          </StackPanel>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Track"" Property=""BorderBrush"" Value=""{DynamicResource Text}""/></Trigger>
            <!-- Grey while the step is not ticked; blue (fill when on, outline when off) once it will be applied: Tag = armed. -->
            <Trigger Property=""IsChecked"" Value=""True"">
              <Setter TargetName=""State"" Property=""Text"" Value=""{DynamicResource ToggleOn}""/>
              <Setter TargetName=""Track"" Property=""Background"" Value=""{DynamicResource Muted}""/>
              <Setter TargetName=""Track"" Property=""BorderThickness"" Value=""0""/>
              <Setter TargetName=""Knob"" Property=""HorizontalAlignment"" Value=""Right""/>
              <Setter TargetName=""Knob"" Property=""Fill"" Value=""{DynamicResource Field}""/>
            </Trigger>
            <MultiTrigger>
              <MultiTrigger.Conditions>
                <Condition Property=""IsChecked"" Value=""False""/>
                <Condition Property=""Tag"" Value=""armed""/>
              </MultiTrigger.Conditions>
              <Setter TargetName=""Track"" Property=""BorderBrush"" Value=""{DynamicResource Accent}""/>
              <Setter TargetName=""Knob"" Property=""Fill"" Value=""{DynamicResource Accent}""/>
            </MultiTrigger>
            <MultiTrigger>
              <MultiTrigger.Conditions>
                <Condition Property=""IsChecked"" Value=""True""/>
                <Condition Property=""Tag"" Value=""armed""/>
              </MultiTrigger.Conditions>
              <Setter TargetName=""Track"" Property=""Background"" Value=""{DynamicResource Accent}""/>
            </MultiTrigger>
            <Trigger Property=""IsEnabled"" Value=""False"">
              <Setter Property=""Foreground"" Value=""{DynamicResource Muted}""/>
              <Setter Property=""Cursor"" Value=""Arrow""/>
              <Setter TargetName=""Track"" Property=""Opacity"" Value=""0.5""/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType=""RadioButton"">
    <Setter Property=""Foreground"" Value=""{DynamicResource Text}""/>
    <Setter Property=""FontSize"" Value=""13.333""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""FocusVisualStyle"" Value=""{StaticResource Focus}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""RadioButton"">
          <Grid Background=""Transparent"">
            <Grid.ColumnDefinitions><ColumnDefinition Width=""Auto""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
            <Grid Width=""20"" Height=""20"" Margin=""2"" VerticalAlignment=""Center"">
              <Ellipse x:Name=""Ring"" Fill=""{DynamicResource Field}"" Stroke=""{DynamicResource Muted}"" StrokeThickness=""1.2""/>
              <Ellipse x:Name=""Dot"" Width=""8.4"" Height=""8.4"" Fill=""{DynamicResource OnAccent}"" Visibility=""Collapsed""/>
            </Grid>
            <ContentPresenter Grid.Column=""1"" Margin=""10,0,0,0"" VerticalAlignment=""Center"" RecognizesAccessKey=""False""/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""Ring"" Property=""Stroke"" Value=""{DynamicResource Text}""/>
              <Setter TargetName=""Dot"" Property=""Width"" Value=""9.6""/>
              <Setter TargetName=""Dot"" Property=""Height"" Value=""9.6""/>
            </Trigger>
            <Trigger Property=""IsChecked"" Value=""True"">
              <Setter TargetName=""Ring"" Property=""Fill"" Value=""{DynamicResource Accent}""/>
              <Setter TargetName=""Ring"" Property=""StrokeThickness"" Value=""0""/>
              <Setter TargetName=""Dot"" Property=""Visibility"" Value=""Visible""/>
            </Trigger>
            <Trigger Property=""IsEnabled"" Value=""False""><Setter Property=""Foreground"" Value=""{DynamicResource Muted}""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType=""ComboBoxItem"">
    <Setter Property=""Foreground"" Value=""{DynamicResource Text}""/>
    <Setter Property=""Padding"" Value=""8,6""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""FocusVisualStyle"" Value=""{x:Null}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ComboBoxItem"">
          <Border x:Name=""Item"" CornerRadius=""4"" Background=""Transparent"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"">
            <ContentPresenter/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsSelected"" Value=""True""><Setter TargetName=""Item"" Property=""Background"" Value=""{DynamicResource NavSelected}""/></Trigger>
            <Trigger Property=""IsHighlighted"" Value=""True""><Setter TargetName=""Item"" Property=""Background"" Value=""{DynamicResource RowHover}""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType=""ComboBox"">
    <Setter Property=""Foreground"" Value=""{DynamicResource Text}""/>
    <Setter Property=""FontSize"" Value=""13.333""/>
    <Setter Property=""Height"" Value=""34""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""FocusVisualStyle"" Value=""{StaticResource Focus}""/>
    <Setter Property=""MaxDropDownHeight"" Value=""460""/>
    <Setter Property=""ScrollViewer.CanContentScroll"" Value=""True""/>
    <Setter Property=""ItemTemplate"">
      <Setter.Value>
        <DataTemplate><TextBlock Text=""{Binding}"" TextTrimming=""CharacterEllipsis""/></DataTemplate>
      </Setter.Value>
    </Setter>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ComboBox"">
          <Grid>
            <ToggleButton Focusable=""False"" ClickMode=""Press""
                IsChecked=""{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"">
              <ToggleButton.Template>
                <ControlTemplate TargetType=""ToggleButton"">
                  <Border x:Name=""Face"" CornerRadius=""4"" Background=""{DynamicResource Field}"" BorderBrush=""{DynamicResource FieldBorder}"" BorderThickness=""1"" SnapsToDevicePixels=""True"">
                    <Path x:Name=""Arrow"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"" Margin=""0,1,12,0"" Data=""M0,0 L4,4 L8,0""
                          Stroke=""{DynamicResource Muted}"" StrokeThickness=""1.3"" StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round"" StrokeLineJoin=""Round""/>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property=""IsMouseOver"" Value=""True"">
                      <Setter TargetName=""Face"" Property=""Background"" Value=""{DynamicResource FieldHover}""/>
                      <Setter TargetName=""Face"" Property=""BorderBrush"" Value=""{DynamicResource Muted}""/>
                      <Setter TargetName=""Arrow"" Property=""Stroke"" Value=""{DynamicResource Text}""/>
                    </Trigger>
                    <Trigger Property=""IsChecked"" Value=""True"">
                      <Setter TargetName=""Face"" Property=""Background"" Value=""{DynamicResource FieldHover}""/>
                      <Setter TargetName=""Face"" Property=""BorderBrush"" Value=""{DynamicResource Accent}""/>
                      <Setter TargetName=""Arrow"" Property=""Data"" Value=""M0,4 L4,0 L8,4""/>
                      <Setter TargetName=""Arrow"" Property=""Stroke"" Value=""{DynamicResource Text}""/>
                    </Trigger>
                    <Trigger Property=""IsEnabled"" Value=""False"">
                      <Setter TargetName=""Face"" Property=""Background"" Value=""{DynamicResource ButtonDisabled}""/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </ToggleButton.Template>
            </ToggleButton>
            <ContentPresenter IsHitTestVisible=""False"" Margin=""10,0,32,0"" VerticalAlignment=""Center"" HorizontalAlignment=""Left""
                Content=""{TemplateBinding SelectionBoxItem}"" ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}""
                ContentStringFormat=""{TemplateBinding SelectionBoxItemStringFormat}""/>
            <Popup x:Name=""PART_Popup"" Placement=""Bottom"" VerticalOffset=""2"" AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Fade""
                   IsOpen=""{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}}"">
              <Border Margin=""0,0,10,10"" TextOptions.TextFormattingMode=""Display""
                      MaxHeight=""{TemplateBinding MaxDropDownHeight}"" Background=""{DynamicResource Surface}""
                      BorderBrush=""{DynamicResource CardBorder}"" BorderThickness=""1"" CornerRadius=""6"" Padding=""4"">
                <Border.Effect><DropShadowEffect BlurRadius=""10"" ShadowDepth=""2"" Opacity=""0.22""/></Border.Effect>
                <ScrollViewer CanContentScroll=""True""><ItemsPresenter KeyboardNavigation.DirectionalNavigation=""Contained""/></ScrollViewer>
              </Border>
            </Popup>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsEnabled"" Value=""False""><Setter Property=""Foreground"" Value=""{DynamicResource Muted}""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType=""TextBox"">
    <Setter Property=""Foreground"" Value=""{DynamicResource Text}""/>
    <Setter Property=""CaretBrush"" Value=""{DynamicResource Text}""/>
    <Setter Property=""SelectionBrush"" Value=""{DynamicResource Accent}""/>
    <Setter Property=""FontSize"" Value=""13.333""/>
    <Setter Property=""Height"" Value=""34""/>
    <Setter Property=""Padding"" Value=""8,0""/>
    <Setter Property=""FocusVisualStyle"" Value=""{x:Null}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""TextBox"">
          <Grid>
            <Border x:Name=""Face"" CornerRadius=""4"" Background=""{DynamicResource Field}"" BorderBrush=""{DynamicResource FieldBorder}"" BorderThickness=""1"" SnapsToDevicePixels=""True"">
              <ScrollViewer x:Name=""PART_ContentHost"" Margin=""{TemplateBinding Padding}"" VerticalAlignment=""Center"" Focusable=""False""
                  HorizontalScrollBarVisibility=""Hidden"" VerticalScrollBarVisibility=""Hidden""/>
            </Border>
            <Border x:Name=""Bar"" Height=""2"" VerticalAlignment=""Bottom"" Margin=""4,0,4,1"" CornerRadius=""1"" Background=""{DynamicResource Accent}"" Visibility=""Collapsed""/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Face"" Property=""BorderBrush"" Value=""{DynamicResource Muted}""/></Trigger>
            <Trigger Property=""IsKeyboardFocused"" Value=""True"">
              <Setter TargetName=""Face"" Property=""BorderBrush"" Value=""{DynamicResource Accent}""/>
              <Setter TargetName=""Bar"" Property=""Visibility"" Value=""Visible""/>
            </Trigger>
            <Trigger Property=""IsEnabled"" Value=""False""><Setter TargetName=""Face"" Property=""Background"" Value=""{DynamicResource ButtonDisabled}""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType=""PasswordBox"">
    <Setter Property=""Foreground"" Value=""{DynamicResource Text}""/>
    <Setter Property=""SelectionBrush"" Value=""{DynamicResource Accent}""/>
    <Setter Property=""FontSize"" Value=""13.333""/>
    <Setter Property=""Height"" Value=""34""/>
    <Setter Property=""Padding"" Value=""8,0""/>
    <Setter Property=""FocusVisualStyle"" Value=""{x:Null}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""PasswordBox"">
          <Grid>
            <Border x:Name=""Face"" CornerRadius=""4"" Background=""{DynamicResource Field}"" BorderBrush=""{DynamicResource FieldBorder}"" BorderThickness=""1"" SnapsToDevicePixels=""True"">
              <ScrollViewer x:Name=""PART_ContentHost"" Margin=""{TemplateBinding Padding}"" VerticalAlignment=""Center"" Focusable=""False""
                  HorizontalScrollBarVisibility=""Hidden"" VerticalScrollBarVisibility=""Hidden""/>
            </Border>
            <Border x:Name=""Bar"" Height=""2"" VerticalAlignment=""Bottom"" Margin=""4,0,4,1"" CornerRadius=""1"" Background=""{DynamicResource Accent}"" Visibility=""Collapsed""/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Face"" Property=""BorderBrush"" Value=""{DynamicResource Muted}""/></Trigger>
            <Trigger Property=""IsKeyboardFocusWithin"" Value=""True"">
              <Setter TargetName=""Face"" Property=""BorderBrush"" Value=""{DynamicResource Accent}""/>
              <Setter TargetName=""Bar"" Property=""Visibility"" Value=""Visible""/>
            </Trigger>
            <Trigger Property=""IsEnabled"" Value=""False""><Setter TargetName=""Face"" Property=""Background"" Value=""{DynamicResource ButtonDisabled}""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key=""ScrollPage"" TargetType=""RepeatButton"">
    <Setter Property=""Focusable"" Value=""False""/>
    <Setter Property=""IsTabStop"" Value=""False""/>
    <Setter Property=""Template"">
      <Setter.Value><ControlTemplate TargetType=""RepeatButton""><Border Background=""Transparent""/></ControlTemplate></Setter.Value>
    </Setter>
  </Style>
  <Style x:Key=""ScrollThumbV"" TargetType=""Thumb"">
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Thumb"">
          <Border x:Name=""Bar"" Width=""4"" CornerRadius=""3"" Background=""{DynamicResource Muted}"" Opacity=""0.55"" HorizontalAlignment=""Center""/>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Bar"" Property=""Width"" Value=""7""/><Setter TargetName=""Bar"" Property=""Opacity"" Value=""0.85""/></Trigger>
            <Trigger Property=""IsDragging"" Value=""True""><Setter TargetName=""Bar"" Property=""Width"" Value=""7""/><Setter TargetName=""Bar"" Property=""Opacity"" Value=""1""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key=""ScrollThumbH"" TargetType=""Thumb"">
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Thumb"">
          <Border x:Name=""Bar"" Height=""4"" CornerRadius=""3"" Background=""{DynamicResource Muted}"" Opacity=""0.55"" VerticalAlignment=""Center""/>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Bar"" Property=""Height"" Value=""7""/><Setter TargetName=""Bar"" Property=""Opacity"" Value=""0.85""/></Trigger>
            <Trigger Property=""IsDragging"" Value=""True""><Setter TargetName=""Bar"" Property=""Height"" Value=""7""/><Setter TargetName=""Bar"" Property=""Opacity"" Value=""1""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType=""ScrollBar"">
    <Setter Property=""Background"" Value=""Transparent""/>
    <Setter Property=""Width"" Value=""14""/>
    <Setter Property=""MinWidth"" Value=""14""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ScrollBar"">
          <Grid Background=""Transparent"" Margin=""0,4"">
            <Track x:Name=""PART_Track"" IsDirectionReversed=""True"">
              <Track.DecreaseRepeatButton><RepeatButton Command=""ScrollBar.PageUpCommand"" Style=""{StaticResource ScrollPage}""/></Track.DecreaseRepeatButton>
              <Track.IncreaseRepeatButton><RepeatButton Command=""ScrollBar.PageDownCommand"" Style=""{StaticResource ScrollPage}""/></Track.IncreaseRepeatButton>
              <Track.Thumb><Thumb Style=""{StaticResource ScrollThumbV}""/></Track.Thumb>
            </Track>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property=""Orientation"" Value=""Horizontal"">
        <Setter Property=""Width"" Value=""Auto""/>
        <Setter Property=""MinWidth"" Value=""0""/>
        <Setter Property=""Height"" Value=""14""/>
        <Setter Property=""Template"">
          <Setter.Value>
            <ControlTemplate TargetType=""ScrollBar"">
              <Grid Background=""Transparent"" Margin=""4,0"">
                <Track x:Name=""PART_Track"">
                  <Track.DecreaseRepeatButton><RepeatButton Command=""ScrollBar.PageLeftCommand"" Style=""{StaticResource ScrollPage}""/></Track.DecreaseRepeatButton>
                  <Track.IncreaseRepeatButton><RepeatButton Command=""ScrollBar.PageRightCommand"" Style=""{StaticResource ScrollPage}""/></Track.IncreaseRepeatButton>
                  <Track.Thumb><Thumb Style=""{StaticResource ScrollThumbH}""/></Track.Thumb>
                </Track>
              </Grid>
            </ControlTemplate>
          </Setter.Value>
        </Setter>
      </Trigger>
    </Style.Triggers>
  </Style>

  <Style TargetType=""ToolTip"">
    <Setter Property=""TextOptions.TextFormattingMode"" Value=""Display""/>
    <Setter Property=""Foreground"" Value=""{DynamicResource Text}""/>
    <Setter Property=""FontSize"" Value=""12.667""/>
    <Setter Property=""HasDropShadow"" Value=""False""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ToolTip"">
          <Border Background=""{DynamicResource Surface}"" BorderBrush=""{DynamicResource CardBorder}"" BorderThickness=""1"" Padding=""12,8"">
            <TextBlock Text=""{Binding Content, RelativeSource={RelativeSource TemplatedParent}}"" TextWrapping=""Wrap"" MaxWidth=""360"" LineHeight=""18""/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType=""ContextMenu"">
    <Setter Property=""TextOptions.TextFormattingMode"" Value=""Display""/>
    <Setter Property=""Foreground"" Value=""{DynamicResource Text}""/>
    <Setter Property=""FontSize"" Value=""13.333""/>
    <Setter Property=""HasDropShadow"" Value=""False""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ContextMenu"">
          <Border Background=""{DynamicResource Surface}"" BorderBrush=""{DynamicResource CardBorder}"" BorderThickness=""1"" Padding=""4"">
            <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Cycle""/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType=""MenuItem"">
    <Setter Property=""Foreground"" Value=""{DynamicResource Text}""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""MenuItem"">
          <Border x:Name=""Item"" CornerRadius=""4"" Background=""Transparent"" Padding=""14,7,24,7"">
            <ContentPresenter ContentSource=""Header"" RecognizesAccessKey=""False""/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsHighlighted"" Value=""True""><Setter TargetName=""Item"" Property=""Background"" Value=""{DynamicResource RowHover}""/></Trigger>
            <Trigger Property=""IsEnabled"" Value=""False""><Setter Property=""Foreground"" Value=""{DynamicResource Muted}""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";

        internal static void Install(ResourceDictionary resources)
        {
            WindowsTheme.Install(resources);
            string xaml = Header + Focus +
                String.Format(ButtonTemplate, "", "ButtonFace", "ButtonHover", "ButtonPressed", "Text", "1") +
                String.Format(ButtonTemplate, "x:Key=\"Primary\"", "Accent", "AccentHover", "AccentPressed", "OnAccent", "0") +
                Rest;
            resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(xaml));
        }
    }
}
