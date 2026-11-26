using System.Runtime.InteropServices;

namespace MMTerminal.Rdp;

/// <summary>
/// Hosts Microsoft's Remote Desktop ActiveX (mstscax.dll, the engine behind mstsc.exe).
/// The SDK's dotnet build cannot generate AxImp wrappers, so the control is created by CLSID
/// and driven through IDispatch (dynamic), plus the one vtable interface we need for the password.
/// </summary>
internal sealed class RdpAxHost : System.Windows.Forms.AxHost
{
    // "NotSafeForScripting" variants: the only ones that accept a password from the host.
    public static readonly string[] Clsids =
    [
        "A0C63C30-F08D-4AB4-907C-34905D770C7D", // MsRdpClient10NotSafeForScripting
        "8B918B82-7985-4C24-89DF-C33AD2BBFBCD", // MsRdpClient9NotSafeForScripting
    ];

    public RdpAxHost(string clsid) : base(clsid)
    {
    }

    public object? Ocx { get; private set; }

    protected override void AttachInterfaces() => Ocx = GetOcx();
}

/// <summary>IMsTscNonScriptable: only the first method (ClearTextPassword setter) is used; vtable order matters.</summary>
[ComImport]
[Guid("C1E6743A-41C1-4A74-832A-0DD06C1C7A0E")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMsTscNonScriptable
{
    void SetClearTextPassword([In, MarshalAs(UnmanagedType.BStr)] string password);
}

/// <summary>
/// IMsRdpClientNonScriptable (mstsax.idl): IMsTscNonScriptable's ten members, then two of its own.
/// COM interop does not inherit vtables, so the base members are repeated in their exact order.
/// </summary>
[ComImport]
[Guid("2F079C4C-87B2-4AFD-97AB-20CDB43038AE")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMsRdpClientNonScriptable
{
    void SetClearTextPassword([In, MarshalAs(UnmanagedType.BStr)] string password);
    void SetPortablePassword([In, MarshalAs(UnmanagedType.BStr)] string value);
    [return: MarshalAs(UnmanagedType.BStr)] string GetPortablePassword();
    void SetPortableSalt([In, MarshalAs(UnmanagedType.BStr)] string value);
    [return: MarshalAs(UnmanagedType.BStr)] string GetPortableSalt();
    void SetBinaryPassword([In, MarshalAs(UnmanagedType.BStr)] string value);
    [return: MarshalAs(UnmanagedType.BStr)] string GetBinaryPassword();
    void SetBinarySalt([In, MarshalAs(UnmanagedType.BStr)] string value);
    [return: MarshalAs(UnmanagedType.BStr)] string GetBinarySalt();
    void ResetPassword();

    void NotifyRedirectDeviceChange(UIntPtr wParam, IntPtr lParam);

    /// <summary>Key presses into the session: scan codes (| 0x100 for extended keys), with key-up flags.</summary>
    void SendKeys(int numKeys,
        [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] short[] keyUp,
        [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] int[] keyData);
}

/// <summary>
/// IMsRdpClientNonScriptable3, for the drive collection. Vtable order checked against mstscax.dll's type library:
/// IMsRdpClientNonScriptable's members, UIParentWindowHandle (NonScriptable2), then its own up to DriveCollection.
/// </summary>
[ComImport]
[Guid("B3378D90-0728-45C7-8ED7-B6159FB92219")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMsRdpClientNonScriptable3
{
    void SetClearTextPassword([In, MarshalAs(UnmanagedType.BStr)] string password);
    void SetPortablePassword([In, MarshalAs(UnmanagedType.BStr)] string value);
    [return: MarshalAs(UnmanagedType.BStr)] string GetPortablePassword();
    void SetPortableSalt([In, MarshalAs(UnmanagedType.BStr)] string value);
    [return: MarshalAs(UnmanagedType.BStr)] string GetPortableSalt();
    void SetBinaryPassword([In, MarshalAs(UnmanagedType.BStr)] string value);
    [return: MarshalAs(UnmanagedType.BStr)] string GetBinaryPassword();
    void SetBinarySalt([In, MarshalAs(UnmanagedType.BStr)] string value);
    [return: MarshalAs(UnmanagedType.BStr)] string GetBinarySalt();
    void ResetPassword();
    void NotifyRedirectDeviceChange(UIntPtr wParam, IntPtr lParam);
    void SendKeys(int numKeys,
        [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] short[] keyUp,
        [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] int[] keyData);

    void SetUIParentWindowHandle(IntPtr handle);
    IntPtr GetUIParentWindowHandle();

    void SetShowRedirectionWarningDialog([MarshalAs(UnmanagedType.VariantBool)] bool value);
    [return: MarshalAs(UnmanagedType.VariantBool)] bool GetShowRedirectionWarningDialog();
    void SetPromptForCredentials([MarshalAs(UnmanagedType.VariantBool)] bool value);
    [return: MarshalAs(UnmanagedType.VariantBool)] bool GetPromptForCredentials();
    void SetNegotiateSecurityLayer([MarshalAs(UnmanagedType.VariantBool)] bool value);
    [return: MarshalAs(UnmanagedType.VariantBool)] bool GetNegotiateSecurityLayer();
    void SetEnableCredSspSupport([MarshalAs(UnmanagedType.VariantBool)] bool value);
    [return: MarshalAs(UnmanagedType.VariantBool)] bool GetEnableCredSspSupport();
    void SetRedirectDynamicDrives([MarshalAs(UnmanagedType.VariantBool)] bool value);
    [return: MarshalAs(UnmanagedType.VariantBool)] bool GetRedirectDynamicDrives();
    void SetRedirectDynamicDevices([MarshalAs(UnmanagedType.VariantBool)] bool value);
    [return: MarshalAs(UnmanagedType.VariantBool)] bool GetRedirectDynamicDevices();
    [return: MarshalAs(UnmanagedType.IUnknown)] object GetDeviceCollection();
    IMsRdpDriveCollection GetDriveCollection();
}

/// <summary>The local drives the control can share (not IDispatch: vtable only).</summary>
[ComImport]
[Guid("7FF17599-DA2C-4677-AD35-F60C04FE1585")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMsRdpDriveCollection
{
    void RescanDrives([MarshalAs(UnmanagedType.VariantBool)] bool invalidateExisting);
    IMsRdpDrive GetDriveByIndex(uint index);
    uint GetDriveCount();
}

[ComImport]
[Guid("D28B5458-F694-47A8-8E61-40356A767E46")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMsRdpDrive
{
    /// <summary>E.g. "C:\ " or "D:\ (Dati)".</summary>
    [return: MarshalAs(UnmanagedType.BStr)] string GetName();
    void SetRedirectionState([MarshalAs(UnmanagedType.VariantBool)] bool redirect);
    [return: MarshalAs(UnmanagedType.VariantBool)] bool GetRedirectionState();
}

internal static class RdpEvents
{
    /// <summary>IMsTscAxEvents dispinterface.</summary>
    public static readonly Guid Iid = new("336D5562-EFA8-482E-8CB3-C5C0FC7A7DB6");

    public const int OnConnecting = 1;
    public const int OnConnected = 2;
    public const int OnLoginComplete = 3;
    public const int OnDisconnected = 4;
    public const int OnFatalError = 10;
}

internal static class RdpDisconnectReasons
{
    // The normal endings: closed here, logged off / disconnected on the remote side.
    public static bool IsNormal(int reason) => reason is 1 or 2 or 3;

    /// <summary>Bad user name or password (CredSSP / NLA).</summary>
    public static bool IsLogonFailure(int reason) => reason is 2055 or 2567 or 2823 or 3335;
}

internal static class RdpUserName
{
    /// <summary>
    /// The ActiveX does not split "DOMAIN\user" the way mstsc does, so the domain goes in its own property.
    /// "user@domain" (UPN) is sent whole with no domain: the UPN suffix is not always the NetBIOS domain.
    /// </summary>
    public static (string User, string Domain) Split(string? userName)
    {
        var value = (userName ?? "").Trim();
        var slash = value.IndexOf('\\');
        if (slash > 0 && slash < value.Length - 1)
            return (value[(slash + 1)..], value[..slash]);
        return (value, "");
    }
}
