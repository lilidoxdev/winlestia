// Surfaces posées sur le verre : la même matière, à peine nuancée (glassLayer du shell), sans contour. Pinceaux vivants : ils reprennent
// les couleurs pleines d'origine dès que le verre s'éteint (absent, style « actuel », contraste élevé).
using System;
using System.Windows;
using System.Windows.Media;
using PanneauxGlass;

namespace WinlestiaFiles;

internal static class GlassSurface
{
    // Voiles au-dessus du verre : d'encre en sombre, de surface en clair (toujours vers la lumière). Le volet actif ressort par sa nuance
    // et un reflet en haut, jamais par un trait.
    const byte Card = 11, Front = 16, Back = 5, Input = 14;
    const byte LightCard = 56, LightFront = 96, LightBack = 30, LightInput = 84;
    // Pire empilement sous du texte secondaire : ligne survolée (UI.Hover), en sombre par-dessus le volet actif.
    internal const double HoverVeil = 20 / 255.0, WorstVeil = 1 - (1 - Front / 255.0) * (1 - HoverVeil);

    internal static readonly SolidColorBrush Panel = new(), Active = new(), Quiet = new(), Field = new();
    static readonly GradientStop shine = new(Colors.Transparent, 0), fade = new(Colors.Transparent, .5);
    // Contour des cartes : aucun sur le verre.
    internal static readonly SolidColorBrush Edge = new();
    // Contour du volet actif : la lumière du liseré, venue du haut, éteinte à mi-hauteur.
    internal static readonly LinearGradientBrush ActiveEdge =
        new(new GradientStopCollection { shine, fade }, new Point(.35, 0), new Point(.5, 1));
    static SolidColorBrush? witness;

    static GlassSurface()
    {
        GlassBackdrop.Changed += Refresh;
        Refresh();
    }

    // Couleurs relues quand la palette ou le verre change ; le pinceau témoin est repeint par UI.RepaintAll.
    internal static void Refresh()
    {
        var alive = UI.T(M3Role.OnSurface, Card);
        if (!ReferenceEquals(alive, witness))
            (witness = alive).Changed += (_, _) => Refresh();
        bool glass = GlassBackdrop.IsActive;
        bool dark = Theme.Current.IsDark;
        Color veil = Theme.Current.Role(dark ? M3Role.OnSurface : M3Role.Surface), container = Theme.Current.Role(M3Role.SurfaceContainer);
        Color Veil(byte onDark, byte onLight) => Color.FromArgb(dark ? onDark : onLight, veil.R, veil.G, veil.B);
        Color solid = Color.FromArgb(0xF2, container.R, container.G, container.B);
        Panel.Color = glass ? Veil(Card, LightCard) : solid;
        Active.Color = glass ? Veil(Front, LightFront) : solid;
        Quiet.Color = glass ? Veil(Back, LightBack) : solid;
        Field.Color = glass ? Veil(Input, LightInput) : container;
        Color line = Theme.Current.Role(M3Role.OutlineVariant), accent = Theme.Current.Role(M3Role.Primary), light = GlassBackdrop.Shine;
        Edge.Color = Color.FromArgb((byte)(glass ? 0 : 120), line.R, line.G, line.B);
        shine.Color = glass ? Color.FromArgb((byte)(dark ? 90 : 220), light.R, light.G, light.B)
            : Color.FromArgb(170, accent.R, accent.G, accent.B);
        fade.Color = glass ? Color.FromArgb(0, light.R, light.G, light.B) : shine.Color;
    }
}
