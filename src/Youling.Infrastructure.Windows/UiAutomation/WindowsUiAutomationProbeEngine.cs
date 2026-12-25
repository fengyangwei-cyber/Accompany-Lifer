using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Interop.UIAutomationClient;

namespace Youling.Infrastructure.Windows.UiAutomation;

/// <summary>
/// 只读取控件类型、类名、框架、边界和无障碍布尔状态。
/// 从不读取 Name、Value、TextPattern、AutomationId 或密码字段内容。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsUiAutomationProbeEngine : IUiAutomationProbeEngine, IDisposable
{
    private const int AccessDeniedHResult = unchecked((int)0x80070005);
    private const int Succeeded = 0;
    private const int SucceededFalse = 1;
    private const int RpChangedMode = unchecked((int)0x80010106);
    private const uint CoInitMultithreaded = 0;
    private readonly IUIAutomation _automation;
    private readonly bool _ownsComInitialization;
    private bool _disposed;

    public WindowsUiAutomationProbeEngine()
    {
        var comResult = CoInitializeEx(0, CoInitMultithreaded);
        _ownsComInitialization = comResult is Succeeded or SucceededFalse;
        if (!_ownsComInitialization && comResult != RpChangedMode)
        {
            throw new COMException("COM initialization failed for UI Automation.", comResult);
        }

        try
        {
            try
            {
                _automation = new CUIAutomation8Class();
            }
            catch
            {
                _automation = new CUIAutomationClass();
            }
        }
        catch
        {
            if (_ownsComInitialization)
            {
                CoUninitialize();
            }

            throw;
        }
    }

    public UiAutomationProbeResponse Probe(UiAutomationProbeRequest request)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IUIAutomationElement? root;
        try
        {
            root = _automation.ElementFromHandle(
                new IntPtr(unchecked((long)request.WindowHandle)));
        }
        catch (COMException exception) when (exception.HResult == AccessDeniedHResult)
        {
            return Failed(
                request,
                UiAutomationProbeStatus.AccessDenied,
                "access_denied");
        }
        catch
        {
            return Failed(
                request,
                UiAutomationProbeStatus.Unavailable,
                "element_unavailable");
        }

        if (root is null)
        {
            return Failed(
                request,
                UiAutomationProbeStatus.NoElement,
                "element_unavailable");
        }

        try
        {
            var walker = _automation.ControlViewWalker;
            var queue = new Queue<ElementAtDepth>();
            queue.Enqueue(new(root, 0));
            var controls = new List<UiControlSummary>(
                Math.Min(request.Limits.MaximumNodes, 256));
            var containsPasswordField = false;
            var truncated = false;

            while (queue.Count > 0)
            {
                if (controls.Count >= request.Limits.MaximumNodes)
                {
                    truncated = true;
                    break;
                }

                var current = queue.Dequeue();
                var element = current.Element;
                var isPassword = ReadBoolean(element.CurrentIsPassword);
                containsPasswordField |= isPassword;
                var control = new UiControlSummary(
                    current.Depth,
                    ControlTypeName(element.CurrentControlType),
                    isPassword ? null : Limit(element.CurrentClassName, 64),
                    isPassword ? null : Limit(element.CurrentFrameworkId, 32),
                    ToBounds(element.CurrentBoundingRectangle),
                    ReadBoolean(element.CurrentIsEnabled),
                    ReadBoolean(element.CurrentIsKeyboardFocusable),
                    ReadBoolean(element.CurrentHasKeyboardFocus),
                    isPassword);
                controls.Add(control);

                if (current.Depth >= request.Limits.MaximumDepth)
                {
                    if (CurrentChild(walker, element) is not null)
                    {
                        truncated = true;
                    }

                    continue;
                }

                var child = CurrentChild(walker, element);
                while (child is not null)
                {
                    if (queue.Count + controls.Count >= request.Limits.MaximumNodes)
                    {
                        truncated = true;
                        break;
                    }

                    queue.Enqueue(new(child, current.Depth + 1));
                    child = walker.GetNextSiblingElement(child);
                }
            }

            return new(
                UiAutomationProbeProtocol.CurrentVersion,
                request.RequestId,
                UiAutomationProbeStatus.Ok,
                controls,
                containsPasswordField,
                truncated,
                ErrorCode: null);
        }
        catch (COMException exception) when (exception.HResult == AccessDeniedHResult)
        {
            return Failed(
                request,
                UiAutomationProbeStatus.AccessDenied,
                "access_denied");
        }
        catch
        {
            // 无法安全确认 IsPassword 时按敏感处理，不返回任何已读结构。
            return Failed(
                request,
                UiAutomationProbeStatus.Unavailable,
                "probe_failed_closed");
        }
    }

    private static IUIAutomationElement? CurrentChild(
        IUIAutomationTreeWalker walker,
        IUIAutomationElement parent) =>
        walker.GetFirstChildElement(parent);

    private static UiAutomationProbeResponse Failed(
        UiAutomationProbeRequest request,
        UiAutomationProbeStatus status,
        string errorCode) =>
        new(
            UiAutomationProbeProtocol.CurrentVersion,
            request.RequestId,
            status,
            [],
            ContainsPasswordField: true,
            Truncated: false,
            errorCode);

    private static UiAutomationBounds ToBounds(tagRECT rectangle) =>
        new(
            rectangle.left,
            rectangle.top,
            Math.Max(0, rectangle.right - rectangle.left),
            Math.Max(0, rectangle.bottom - rectangle.top));

    private static bool ReadBoolean(int value) => value != 0;

    private static string? Limit(string? value, int maximumCharacters) =>
        string.IsNullOrEmpty(value)
            ? null
            : value[..Math.Min(value.Length, maximumCharacters)];

    private static string ControlTypeName(int controlType) =>
        controlType switch
        {
            50000 => "button",
            50001 => "calendar",
            50002 => "checkbox",
            50003 => "combobox",
            50004 => "edit",
            50005 => "hyperlink",
            50006 => "image",
            50007 => "listitem",
            50008 => "list",
            50009 => "menu",
            50010 => "menubar",
            50011 => "menuitem",
            50012 => "progressbar",
            50013 => "radiobutton",
            50014 => "scrollbar",
            50015 => "slider",
            50016 => "spinner",
            50017 => "statusbar",
            50018 => "tab",
            50019 => "tabitem",
            50020 => "text",
            50021 => "toolbar",
            50022 => "tooltip",
            50023 => "tree",
            50024 => "treeitem",
            50025 => "custom",
            50026 => "group",
            50027 => "thumb",
            50028 => "datagrid",
            50029 => "dataitem",
            50030 => "document",
            50031 => "splitbutton",
            50032 => "window",
            50033 => "pane",
            50034 => "header",
            50035 => "headeritem",
            50036 => "table",
            50037 => "titlebar",
            50038 => "separator",
            50039 => "semanticzoom",
            50040 => "appbar",
            _ => "other"
        };

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (Marshal.IsComObject(_automation))
        {
            _ = Marshal.FinalReleaseComObject(_automation);
        }

        if (_ownsComInitialization)
        {
            CoUninitialize();
        }
    }

    private sealed record ElementAtDepth(
        IUIAutomationElement Element,
        int Depth);

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(nint reserved, uint coInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();
}
