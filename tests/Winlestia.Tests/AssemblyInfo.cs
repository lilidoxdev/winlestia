// Les tests partagent de l'etat global (Store.State, WINLESTIA_DATA_DIR, registre sandbox) : pas de parallelisme.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

// Aucun test ne doit ouvrir le vrai Winlestia Fichiers (copié à côté des tests, option active par défaut).
static class NoRealFiles
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Init() => PanneauxGlass.FilesRouting.Usable = () => false;
}
