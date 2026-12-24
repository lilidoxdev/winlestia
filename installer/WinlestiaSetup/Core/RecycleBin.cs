// Mise à la Corbeille sans aucune fenêtre, et jamais de suppression définitive : IFileOperation annonce, avant chaque
// élément, s'il peut être recyclé ; sinon l'opération est refusée.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace WinlestiaSetup;

static class RecycleBin
{
    const uint Silent = 0x4, NoConfirmation = 0x10, AllowUndo = 0x40, NoErrorUi = 0x400;
    const uint RecycleOnDelete = 0x80000, EarlyFailure = 0x100000, CanRecycle = 0x80;
    const int Abort = unchecked((int)0x80004004);

    public static bool TryRecycle(string path)
    {
        var done = false;
        // IFileOperation exige un fil STA.
        var thread = new Thread(() =>
        {
            try { done = Delete(Path.GetFullPath(path)); }
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidCastException) { }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return done && !File.Exists(path) && !Directory.Exists(path);
    }

    static bool Delete(string path)
    {
        var operation = (IFileOperation)Activator.CreateInstance(
            Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"))!)!;
        try
        {
            operation.SetOperationFlags(Silent | NoConfirmation | AllowUndo | NoErrorUi | RecycleOnDelete | EarlyFailure);
            var iid = typeof(IShellItem).GUID;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var item);
            operation.DeleteItem(item, new Guard());
            return operation.PerformOperations() == 0 && !operation.GetAnyOperationsAborted();
        }
        finally { Marshal.ReleaseComObject(operation); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid,
        out IShellItem item);

    // Sans le type, le marshaling passerait le pointeur IUnknown à la place du pointeur IShellItem.
    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem { }

    // Ordre de la table virtuelle : ne rien réordonner. Les méthodes inutilisées ne sont que des places.
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise(); void Unadvise();
        void SetOperationFlags(uint flags);
        void SetProgressMessage(); void SetProgressDialog(); void SetProperties(); void SetOwnerWindow();
        void ApplyPropertiesToItem(); void ApplyPropertiesToItems(); void RenameItem(); void RenameItems();
        void MoveItem(); void MoveItems(); void CopyItem(); void CopyItems();
        void DeleteItem(IShellItem item, IProgressSink sink);
        void DeleteItems(); void NewItem();
        [PreserveSig] int PerformOperations();
        [return: MarshalAs(UnmanagedType.Bool)] bool GetAnyOperationsAborted();
    }

    [ComVisible(true), Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, IntPtr item, IntPtr name);
        [PreserveSig] int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr created);
        [PreserveSig] int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        [PreserveSig] int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created);
        [PreserveSig] int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        [PreserveSig] int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created);
        [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
        [PreserveSig] int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr created);
        [PreserveSig] int PreNewItem(uint flags, IntPtr folder, IntPtr name);
        [PreserveSig] int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result,
            IntPtr created);
        [PreserveSig] int UpdateProgress(uint total, uint done);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class Guard : IProgressSink
    {
        public int PreDeleteItem(uint flags, IntPtr item) => (flags & CanRecycle) != 0 ? 0 : Abort;
        public int StartOperations() => 0;
        public int FinishOperations(int result) => 0;
        public int PreRenameItem(uint flags, IntPtr item, IntPtr name) => 0;
        public int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr created) => 0;
        public int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) => 0;
        public int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created) => 0;
        public int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) => 0;
        public int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created) => 0;
        public int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr created) => 0;
        public int PreNewItem(uint flags, IntPtr folder, IntPtr name) => 0;
        public int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result,
            IntPtr created) => 0;
        public int UpdateProgress(uint total, uint done) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }
}
