using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace VaxeeProfileSwitcher;

internal sealed record HidDevice(
    string DevicePath,
    ushort VendorId,
    ushort ProductId,
    ushort UsagePage,
    ushort Usage,
    ushort InputReportLength,
    ushort OutputReportLength,
    ushort FeatureReportLength)
{
    public bool IsConfigurationCandidate =>
        UsagePage >= 0xFF00 && FeatureReportLength == PollingRateProtocol.WebHidPayloadLength + 1;

    public static IEnumerable<HidDevice> Enumerate(ushort vendorId, ushort productId)
    {
        NativeMethods.HidD_GetHidGuid(out var hidGuid);

        var deviceInfoSet = NativeMethods.SetupDiGetClassDevs(
            ref hidGuid,
            IntPtr.Zero,
            IntPtr.Zero,
            NativeMethods.DigcfPresent | NativeMethods.DigcfDeviceInterface);

        if (deviceInfoSet == NativeMethods.InvalidHandleValue)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Unable to enumerate HID devices.");
        }

        try
        {
            for (uint index = 0; ; index++)
            {
                var interfaceData = new NativeMethods.SpDeviceInterfaceData
                {
                    Size = Marshal.SizeOf<NativeMethods.SpDeviceInterfaceData>()
                };

                if (!NativeMethods.SetupDiEnumDeviceInterfaces(
                        deviceInfoSet,
                        IntPtr.Zero,
                        ref hidGuid,
                        index,
                        ref interfaceData))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == NativeMethods.ErrorNoMoreItems)
                    {
                        yield break;
                    }

                    throw new Win32Exception(error, "Unable to enumerate a HID device interface.");
                }

                var path = GetDevicePath(deviceInfoSet, ref interfaceData);
                var device = TryReadDevice(path, out var diagnostic);
                if (device is null && path.Contains("vid_3057&pid_2002", StringComparison.OrdinalIgnoreCase))
                {
                    Console.Error.WriteLine($"Skipped VAXEE HID path: {path}");
                    Console.Error.WriteLine($"  {diagnostic}");
                }

                if (device is not null && device.VendorId == vendorId && device.ProductId == productId)
                {
                    yield return device;
                }
            }
        }
        finally
        {
            NativeMethods.SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }
    }

    public void SendFeatureTransaction(IReadOnlyList<byte[]> webHidPayloads, TimeSpan delay)
    {
        using var handle = NativeMethods.CreateFile(
            DevicePath,
            NativeMethods.GenericRead | NativeMethods.GenericWrite,
            NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
            IntPtr.Zero,
            NativeMethods.OpenExisting,
            0,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Unable to open the VAXEE HID collection for writing.");
        }

        foreach (var payload in webHidPayloads)
        {
            if (payload.Length + 1 != FeatureReportLength)
            {
                throw new InvalidOperationException(
                    $"Captured report length {payload.Length + 1} does not match device feature-report length {FeatureReportLength}.");
            }

            var nativeReport = new byte[FeatureReportLength];
            nativeReport[0] = PollingRateProtocol.ReportId;
            payload.CopyTo(nativeReport, 1);

            if (!NativeMethods.HidD_SetFeature(handle, nativeReport, nativeReport.Length))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "The dongle rejected a feature report.");
            }

            if (!ReferenceEquals(payload, webHidPayloads[^1]))
            {
                Thread.Sleep(delay);
            }
        }
    }

    public (bool Success, int WindowsError, byte[] Data) ProbeFeatureReport(byte reportId)
    {
        using var handle = NativeMethods.CreateFile(
            DevicePath,
            NativeMethods.GenericRead | NativeMethods.GenericWrite,
            NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
            IntPtr.Zero,
            NativeMethods.OpenExisting,
            0,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            return (false, Marshal.GetLastWin32Error(), Array.Empty<byte>());
        }

        var report = new byte[FeatureReportLength];
        report[0] = reportId;
        var success = NativeMethods.HidD_GetFeature(handle, report, report.Length);
        return (success, success ? 0 : Marshal.GetLastWin32Error(), report);
    }

    private static string GetDevicePath(
        IntPtr deviceInfoSet,
        ref NativeMethods.SpDeviceInterfaceData interfaceData)
    {
        NativeMethods.SetupDiGetDeviceInterfaceDetail(
            deviceInfoSet,
            ref interfaceData,
            IntPtr.Zero,
            0,
            out var requiredSize,
            IntPtr.Zero);

        var error = Marshal.GetLastWin32Error();
        if (requiredSize == 0 || error != NativeMethods.ErrorInsufficientBuffer)
        {
            throw new Win32Exception(error, "Unable to determine the HID device-path length.");
        }

        var detailBuffer = Marshal.AllocHGlobal((int)requiredSize);
        try
        {
            Marshal.WriteInt32(detailBuffer, IntPtr.Size == 8 ? 8 : 6);

            if (!NativeMethods.SetupDiGetDeviceInterfaceDetail(
                    deviceInfoSet,
                    ref interfaceData,
                    detailBuffer,
                    requiredSize,
                    out _,
                    IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Unable to read a HID device path.");
            }

            const int pathOffset = 4;
            return Marshal.PtrToStringUni(IntPtr.Add(detailBuffer, pathOffset))
                   ?? throw new InvalidOperationException("Windows returned an empty HID device path.");
        }
        finally
        {
            Marshal.FreeHGlobal(detailBuffer);
        }
    }

    private static HidDevice? TryReadDevice(string path, out string diagnostic)
    {
        using var handle = NativeMethods.CreateFile(
            path,
            0,
            NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
            IntPtr.Zero,
            NativeMethods.OpenExisting,
            0,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            diagnostic = $"CreateFile failed with Windows error {Marshal.GetLastWin32Error()}.";
            return null;
        }

        var attributes = new NativeMethods.HiddAttributes
        {
            Size = Marshal.SizeOf<NativeMethods.HiddAttributes>()
        };

        if (!NativeMethods.HidD_GetAttributes(handle, ref attributes))
        {
            diagnostic = $"HidD_GetAttributes failed with Windows error {Marshal.GetLastWin32Error()}.";
            return null;
        }

        if (!NativeMethods.HidD_GetPreparsedData(handle, out var preparsedData))
        {
            diagnostic = $"HidD_GetPreparsedData failed with Windows error {Marshal.GetLastWin32Error()}.";
            return null;
        }

        try
        {
            var status = NativeMethods.HidP_GetCaps(preparsedData, out var capabilities);
            if (status < 0)
            {
                diagnostic = $"HidP_GetCaps failed with HID status 0x{status:X8}.";
                return null;
            }

            diagnostic = "OK";
            return new HidDevice(
                path,
                attributes.VendorId,
                attributes.ProductId,
                capabilities.UsagePage,
                capabilities.Usage,
                capabilities.InputReportByteLength,
                capabilities.OutputReportByteLength,
                capabilities.FeatureReportByteLength);
        }
        finally
        {
            NativeMethods.HidD_FreePreparsedData(preparsedData);
        }
    }
}

internal static class NativeMethods
{
    public static readonly IntPtr InvalidHandleValue = new(-1);

    public const uint DigcfPresent = 0x00000002;
    public const uint DigcfDeviceInterface = 0x00000010;
    public const int ErrorInsufficientBuffer = 122;
    public const int ErrorNoMoreItems = 259;

    public const uint GenericRead = 0x80000000;
    public const uint GenericWrite = 0x40000000;
    public const uint FileShareRead = 0x00000001;
    public const uint FileShareWrite = 0x00000002;
    public const uint OpenExisting = 3;

    [StructLayout(LayoutKind.Sequential)]
    public struct SpDeviceInterfaceData
    {
        public int Size;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HiddAttributes
    {
        public int Size;
        public ushort VendorId;
        public ushort ProductId;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HidpCaps
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;

        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")]
    public static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool HidD_GetAttributes(SafeFileHandle device, ref HiddAttributes attributes);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll")]
    public static extern int HidP_GetCaps(IntPtr preparsedData, out HidpCaps capabilities);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool HidD_SetFeature(SafeFileHandle device, byte[] reportBuffer, int reportBufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool HidD_GetFeature(SafeFileHandle device, byte[] reportBuffer, int reportBufferLength);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevs(
        ref Guid classGuid,
        IntPtr enumerator,
        IntPtr parentWindow,
        uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet,
        IntPtr deviceInfoData,
        ref Guid interfaceClassGuid,
        uint memberIndex,
        ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet,
        ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize,
        out uint requiredSize,
        IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFile(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);
}
