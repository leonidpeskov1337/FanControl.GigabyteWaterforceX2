# Discovery is read-only by default. -Probe sends only the existing 99 DA status request.
[CmdletBinding()]
param([switch]$Probe, [switch]$InspectX2, [ValidateRange(0, 65535)][int]$VendorId = 0x1044,
    [ValidateRange(-1, 65535)][int]$ProductId = -1)

$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

public static class WaterforceDiscovery
{
    [StructLayout(LayoutKind.Sequential)] struct InterfaceData
    { public int Size; public Guid ClassGuid; public int Flags; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] struct Attributes
    { public int Size; public ushort Vendor, Product, Version; }
    [StructLayout(LayoutKind.Sequential)] struct Caps
    {
        public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst=17)] public ushort[] Reserved;
        public ushort LinkNodes, InputButtons, InputValues, InputIndices;
        public ushort OutputButtons, OutputValues, OutputIndices;
        public ushort FeatureButtons, FeatureValues, FeatureIndices;
    }
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("setupapi.dll", SetLastError=true)] static extern IntPtr SetupDiGetClassDevsW(ref Guid guid, IntPtr enumerator, IntPtr parent, uint flags);
    [DllImport("setupapi.dll", SetLastError=true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr device, ref Guid guid, uint index, ref InterfaceData data);
    [DllImport("setupapi.dll", SetLastError=true)] static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref InterfaceData data, IntPtr detail, uint size, out uint required, IntPtr device);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("hid.dll", SetLastError=true)] static extern bool HidD_GetAttributes(SafeFileHandle handle, ref Attributes attributes);
    [DllImport("hid.dll", SetLastError=true)] static extern bool HidD_GetProductString(SafeFileHandle handle, byte[] text, int length);
    [DllImport("hid.dll", SetLastError=true)] static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, out Caps caps);

    public static void Run(bool probe, bool inspect, int vendorId, int productId)
    {
        HidD_GetHidGuid(out Guid guid);
        IntPtr set = SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);
        if (set == new IntPtr(-1)) throw new Win32Exception();
        int found = 0;
        try
        {
            for (uint index=0;;index++)
            {
                var data = new InterfaceData { Size=Marshal.SizeOf<InterfaceData>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, index, ref data))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 259) break;
                    throw new Win32Exception(error);
                }
                SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out uint size, IntPtr.Zero);
                IntPtr detail = Marshal.AllocHGlobal((int)size);
                string path;
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, size, out size, IntPtr.Zero)) throw new Win32Exception();
                    path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                }
                finally { Marshal.FreeHGlobal(detail); }
                using (var handle = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (handle.IsInvalid)
                    {
                        if (path.IndexOf("vid_" + vendorId.ToString("x4"), StringComparison.OrdinalIgnoreCase)>=0)
                            Console.WriteLine("Gigabyte descriptor open failed: " + new Win32Exception().Message + " Path=" + path);
                        continue;
                    }
                    var attributes = new Attributes { Size=Marshal.SizeOf<Attributes>() };
                    if (!HidD_GetAttributes(handle, ref attributes) || attributes.Vendor != vendorId
                        || (productId >= 0 && attributes.Product != productId)) continue;
                    found++;
                    byte[] product = new byte[512];
                    string name = HidD_GetProductString(handle, product, product.Length) ? Encoding.Unicode.GetString(product).TrimEnd('\0') : "<unavailable>";
                    Console.WriteLine("VID=0x{0:X4} PID=0x{1:X4} Product={2}", attributes.Vendor, attributes.Product, name);
                    Console.WriteLine("Path=" + path);
                    if (!HidD_GetPreparsedData(handle, out IntPtr preparsed)) { Console.WriteLine("Cannot read HID capabilities."); continue; }
                    Caps caps;
                    int status;
                    try { status = HidP_GetCaps(preparsed, out caps); }
                    finally { HidD_FreePreparsedData(preparsed); }
                    if (status != 0x00110000) { Console.WriteLine("HidP_GetCaps status=0x{0:X8}", status); continue; }
                    Console.WriteLine("UsagePage=0x{0:X4} UsageID=0x{1:X4} MaxInput={2} MaxOutput={3} MaxFeature={4}", caps.UsagePage, caps.Usage, caps.InputLength, caps.OutputLength, caps.FeatureLength);
                    if (inspect && attributes.Vendor == 0x0414 && attributes.Product == 0x7A5E) Inspect(path, caps);
                    else if (probe) Probe(path, caps);
                }
            }
            Console.WriteLine("HID interfaces found for VID 0x{0:X4}: {1}", vendorId, found);
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    static void Inspect(string path, Caps caps)
    {
        foreach (var command in new byte[][] { new byte[]{0xD6}, new byte[]{0xDE}, new byte[]{0xC7},
            new byte[]{0xDD}, new byte[]{0xD9,1}, new byte[]{0xD9,2}, new byte[]{0xDA} })
            Probe(path, caps, command);
    }

    static void Probe(string path, Caps caps, byte[] command = null)
    {
        if (caps.InputLength == 0 || caps.OutputLength < 2)
        { Console.WriteLine("Status probe skipped: incompatible report lengths."); return; }
        try
        {
            using (var handle = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
            {
                if (handle.IsInvalid) throw new Win32Exception();
                using (var stream = new FileStream(handle, FileAccess.ReadWrite, caps.InputLength, true))
                {
                    command = command ?? new byte[]{0xDA};
                    var request = new byte[caps.OutputLength]; request[0]=0x99; command.CopyTo(request, 1);
                    Console.WriteLine("{0:O} TX ({1} bytes): 99 {2}, zero padded", DateTimeOffset.Now, request.Length, BitConverter.ToString(command).Replace('-', ' '));
                    try
                    {
                        using (var timeout = new CancellationTokenSource(2000))
                            stream.WriteAsync(request, 0, request.Length, timeout.Token).GetAwaiter().GetResult();
                    }
                    catch (Exception ex) { Console.WriteLine("Status write failed; trying input read: " + ex.Message); }
                    for (int i=0;i<1;i++)
                    {
                        var response = new byte[caps.InputLength];
                        using (var timeout = new CancellationTokenSource(2000))
                        {
                            int count = stream.ReadAsync(response, 0, response.Length, timeout.Token).GetAwaiter().GetResult();
                            Console.WriteLine("RX ({0} bytes): {1}", count, BitConverter.ToString(response, 0, count).Replace('-', ' '));
                            if (count == 0) break;
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException) { Console.WriteLine("Input read timed out after 2000 ms."); }
        catch (Exception ex) { Console.WriteLine("Status probe failed: " + ex.Message); }
    }
}
'@
[WaterforceDiscovery]::Run($Probe.IsPresent, $InspectX2.IsPresent, $VendorId, $ProductId)
