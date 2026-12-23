using System.Runtime.InteropServices;
using ClosePip.Core;

namespace ClosePip.Interop;

/// <summary>
/// Minimal native UI Automation client used to inspect Chromium's
/// browser-owned Picture-in-Picture frame. Keeping this COM-only avoids a WPF
/// dependency in the self-contained tray executable.
/// </summary>
internal static class UiaNative
{
    internal const int TreeScopeDescendants = 4;
    internal const int UiaControlTypePropertyId = 30003;
    internal const int UiaClassNamePropertyId = 30012;
    internal const int UiaButtonControlType = 50000;

    internal static readonly Guid ClsidCuiAutomation = new("ff48dba4-60ef-4201-aa87-54103eef594e");
}

[ComImport]
[Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUiaAutomation
{
    // The unused methods preserve the native vtable slots of the COM interface.
    [PreserveSig] int CompareElements(IntPtr first, IntPtr second, out int areSame);
    [PreserveSig] int CompareRuntimeIds(IntPtr first, IntPtr second, out int areSame);
    [PreserveSig] int GetRootElement(out IntPtr root);
    [PreserveSig] int ElementFromHandle(
        IntPtr hwnd,
        [MarshalAs(UnmanagedType.Interface)] out IUiaAutomationElement? element);
    [PreserveSig] int ElementFromPoint(IntPtr point, out IntPtr element);
    [PreserveSig] int GetFocusedElement(out IntPtr element);
    [PreserveSig] int GetRootElementBuildCache(IntPtr cacheRequest, out IntPtr root);
    [PreserveSig] int ElementFromHandleBuildCache(IntPtr hwnd, IntPtr cacheRequest, out IntPtr element);
    [PreserveSig] int ElementFromPointBuildCache(IntPtr point, IntPtr cacheRequest, out IntPtr element);
    [PreserveSig] int GetFocusedElementBuildCache(IntPtr cacheRequest, out IntPtr element);
    [PreserveSig] int CreateTreeWalker(IntPtr condition, out IntPtr walker);
    [PreserveSig] int GetControlViewWalker(out IntPtr walker);
    [PreserveSig] int GetContentViewWalker(out IntPtr walker);
    [PreserveSig] int GetRawViewWalker(out IntPtr walker);
    [PreserveSig] int GetRawViewCondition(out IntPtr condition);
    [PreserveSig] int GetControlViewCondition(out IntPtr condition);
    [PreserveSig] int GetContentViewCondition(out IntPtr condition);
    [PreserveSig] int CreateCacheRequest(out IntPtr cacheRequest);
    [PreserveSig] int CreateTrueCondition(
        [MarshalAs(UnmanagedType.Interface)] out IUiaAutomationCondition? condition);
}

[ComImport]
[Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUiaAutomationElement
{
    [PreserveSig] int SetFocus();
    [PreserveSig] int GetRuntimeId(out IntPtr runtimeId);
    [PreserveSig] int FindFirst(int scope, IntPtr condition, out IntPtr found);
    [PreserveSig] int FindAll(
        int scope,
        IUiaAutomationCondition condition,
        [MarshalAs(UnmanagedType.Interface)] out IUiaAutomationElementArray? found);
    [PreserveSig] int FindFirstBuildCache(int scope, IntPtr condition, IntPtr cacheRequest, out IntPtr found);
    [PreserveSig] int FindAllBuildCache(int scope, IntPtr condition, IntPtr cacheRequest, out IntPtr found);
    [PreserveSig] int BuildUpdatedCache(IntPtr cacheRequest, out IntPtr updatedElement);
    [PreserveSig] int GetCurrentPropertyValue(int propertyId, [MarshalAs(UnmanagedType.Struct)] out object? value);
}

[ComImport]
[Guid("14314595-b4bc-4055-95f2-58f2e42c9855")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUiaAutomationElementArray
{
    [PreserveSig] int GetLength(out int length);
    [PreserveSig] int GetElement(
        int index,
        [MarshalAs(UnmanagedType.Interface)] out IUiaAutomationElement? element);
}

[ComImport]
[Guid("352ffba8-0973-437c-a61f-f64cafd81df9")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUiaAutomationCondition
{
}

internal static class UiaApartment
{
    private const int Succeeded = 0;
    private const int SFalse = 1;
    private const uint CoInitMultithreaded = 0x0;

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr reserved, uint coInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();

    /// <summary>Returns true when this call must be paired with <see cref="Leave"/>.</summary>
    internal static bool Enter(out bool uninitialize)
    {
        var hr = CoInitializeEx(IntPtr.Zero, CoInitMultithreaded);
        uninitialize = hr is Succeeded or SFalse;
        return hr >= 0;
    }

    internal static void Leave(bool uninitialize)
    {
        if (uninitialize) CoUninitialize();
    }
}

internal interface IDocumentPipProbe
{
    DocumentPipEvidence Probe(IntPtr hwnd);
}

/// <summary>
/// Confirms Chromium's document-PiP frame by the class names of controls that
/// the browser itself creates. Localized names, page titles and DOM classes
/// are deliberately not used.
/// </summary>
internal sealed class UiaDocumentPipProbe : IDocumentPipProbe
{
    private const string CloseImageButtonClass = "CloseImageButton";
    private const string BackToTabButtonClass = "BackToTabButton";
    private const string LocationIconViewClass = "LocationIconView";

    public DocumentPipEvidence Probe(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return DocumentPipEvidence.None;
        if (!UiaApartment.Enter(out var uninitialize)) return DocumentPipEvidence.None;

        IUiaAutomation? automation = null;
        IUiaAutomationElement? root = null;
        IUiaAutomationCondition? trueCondition = null;
        IUiaAutomationElementArray? elements = null;

        try
        {
            var type = Type.GetTypeFromCLSID(UiaNative.ClsidCuiAutomation);
            if (type is null) return DocumentPipEvidence.None;
            automation = (IUiaAutomation?)Activator.CreateInstance(type);
            if (automation is null) return DocumentPipEvidence.None;

            if (automation.ElementFromHandle(hwnd, out root) < 0 || root is null)
                return DocumentPipEvidence.None;
            if (automation.CreateTrueCondition(out trueCondition) < 0 || trueCondition is null)
                return DocumentPipEvidence.None;
            if (root.FindAll(UiaNative.TreeScopeDescendants, trueCondition, out elements) < 0 ||
                elements is null)
                return DocumentPipEvidence.None;
            if (elements.GetLength(out var length) < 0) return DocumentPipEvidence.None;

            var hasClose = false;
            var hasBackToTab = false;
            var hasOrigin = false;
            for (var index = 0; index < length; index++)
            {
                if (elements.GetElement(index, out var element) < 0 || element is null) continue;
                try
                {
                    if (element.GetCurrentPropertyValue(
                            UiaNative.UiaControlTypePropertyId,
                            out var controlTypeValue) < 0 ||
                        controlTypeValue is not int controlType ||
                        controlType != UiaNative.UiaButtonControlType)
                        continue;
                    if (element.GetCurrentPropertyValue(
                            UiaNative.UiaClassNamePropertyId,
                            out var classNameValue) < 0 ||
                        classNameValue is not string className)
                        continue;

                    if (className == CloseImageButtonClass) hasClose = true;
                    else if (className == BackToTabButtonClass) hasBackToTab = true;
                    else if (className == LocationIconViewClass) hasOrigin = true;
                }
                finally
                {
                    Release(element);
                }
            }

            return new DocumentPipEvidence(hasClose, hasBackToTab, hasOrigin);
        }
        catch
        {
            return DocumentPipEvidence.None;
        }
        finally
        {
            Release(elements);
            Release(trueCondition);
            Release(root);
            Release(automation);
            UiaApartment.Leave(uninitialize);
        }
    }

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
        {
            try
            {
                Marshal.FinalReleaseComObject(value);
            }
            catch
            {
                // Releasing diagnostic helpers must not break detection.
            }
        }
    }
}
