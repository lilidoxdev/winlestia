// Une entrée du menu et ce qu'en disent les lecteurs d'écran.
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PanneauxGlass;

namespace WinlestiaFiles;

internal sealed partial class GlassMenu
{
    sealed class Root : Border
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new RootPeer(this);
    }

    sealed class RootPeer(Root owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Menu;
        protected override string GetClassNameCore() => "GlassMenu";
        protected override bool IsControlElementCore() => true;
    }

    sealed class Row : Border
    {
        internal readonly NativeMenu.Item Item;
        internal readonly IReadOnlyDictionary<uint, string>? Icons;
        internal readonly int Level, Index;
        internal readonly string Label, Shortcut;
        internal readonly char Key;
        internal int Rank, Count;
        internal bool Lit;
        internal readonly GlassMenu Menu;

        internal Row(GlassMenu menu, int level, int index, NativeMenu.Item item, string? icon, bool column, IReadOnlyDictionary<uint,
            string>? icons)
        {
            (Menu, Level, Index, Item, Icons) = (menu, level, index, item, icons);
            (Label, Shortcut, Key) = MenuModel.Split(item.Text);
            MinHeight = Metrics.MenuRow;
            CornerRadius = new CornerRadius(Metrics.MenuRadius);
            Padding = new Thickness(Metrics.MenuInset, 0, Metrics.MenuInset, 0);
            Background = Brushes.Transparent;
            var line = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            if (column)
            {
                var mark = UI.Glyph(icon ?? "", 15);
                mark.Width = Metrics.MenuIcon;
                mark.Margin = new Thickness(0, 0, M3.Sp2, 0);
                mark.TextAlignment = TextAlignment.Center;
                if (item.Checked)
                    mark.Foreground = UI.Accent;
                line.Children.Add(mark);
            }
            FrameworkElement? end = null;
            if (item.Sub != null)
                end = UI.Glyph("\uE76C", 10);
            else if (Shortcut.Length > 0)
                end = UI.Text(Shortcut, M3.FontSmall, UI.Label);
            if (end != null)
            {
                end.Margin = new Thickness(M3.Sp5, 0, 0, 0);
                end.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(end, Dock.Right);
                line.Children.Add(end);
            }
            var label = UI.Text(Label, M3.FontSmall);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            line.Children.Add(label);
            if (item.Disabled)
                line.Opacity = .45;
            Child = line;
        }

        internal void Paint(bool lit)
        {
            Lit = lit;
            Background = lit ? UI.Hover : Brushes.Transparent;
        }

        protected override void OnMouseMove(MouseEventArgs e) => Menu.Over(this);
        protected override void OnMouseDown(MouseButtonEventArgs e) => Menu.pressed = this;
        // Seulement un clic commencé sur l'entrée : le relâchement du clic qui a ouvert le menu ne choisit rien.
        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            bool mine = Menu.pressed == this;
            Menu.pressed = null;
            if (!mine || e.ChangedButton is not (MouseButton.Left or MouseButton.Right))
                return;
            Menu.Move(Level, Index);
            Menu.Run(this, false);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => Item.Sub != null ? new SubPeer(this) : new RowPeer(this);
    }

    class RowPeer(Row row) : FrameworkElementAutomationPeer(row), IInvokeProvider, IToggleProvider
    {
        protected readonly Row Row = row;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.MenuItem;
        protected override string GetClassNameCore() => "GlassMenuItem";
        protected override string GetNameCore() => Row.Label;
        protected override string GetAcceleratorKeyCore() => Row.Shortcut;
        protected override string GetAccessKeyCore() => Row.Key == '\0' ? "" : Row.Key.ToString();
        protected override bool IsEnabledCore() => !Row.Item.Disabled;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
        protected override bool IsKeyboardFocusableCore() => true;
        protected override bool HasKeyboardFocusCore() => Row.Lit;
        protected override void SetFocusCore() => Row.Menu.Move(Row.Level, Row.Index);
        protected override int GetPositionInSetCore() => Row.Rank;
        protected override int GetSizeOfSetCore() => Row.Count;
        protected override List<AutomationPeer> GetChildrenCore() => new();
        public override object? GetPattern(PatternInterface pattern) => pattern switch
        {
            PatternInterface.Invoke when Row.Item.Sub == null => this,
            PatternInterface.Toggle when Row.Item.Checked => this,
            _ => null
        };
        public ToggleState ToggleState => Row.Item.Checked ? ToggleState.On : ToggleState.Off;
        public void Toggle() => Invoke();
        public void Invoke() => Row.Dispatcher.BeginInvoke(() => Row.Menu.Run(Row, false));
    }

    sealed class SubPeer(Row row) : RowPeer(row), IExpandCollapseProvider
    {
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.ExpandCollapse ? this
            : base.GetPattern(pattern);
        public ExpandCollapseState ExpandCollapseState => Row.Menu.levels.Exists(l => l.Root.Tag == Row) ? ExpandCollapseState.Expanded
            : ExpandCollapseState.Collapsed;
        public void Expand() => Row.Menu.OpenSub(Row, false);
        public void Collapse() => Row.Menu.Trim(Row.Level + 1);
    }
}
