param(
    [ValidateSet('next', 'set', 'current', 'list', 'names')][string]$Mode = 'current',
    [string]$Flow = 'out',
    [string]$Name = ''
)
# MyDeck plugin: switch the default audio device through the Windows Core Audio API.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

if (-not ('MyDeckAudio.Devices' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MyDeckAudio
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyConfigClient { }

    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }

    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    // Only SetDefaultEndpoint is called; the slots before it keep the vtable order.
    [Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        void GetMixFormat(); void GetDeviceFormat(); void ResetDeviceFormat(); void SetDeviceFormat();
        void GetProcessingPeriod(); void SetProcessingPeriod(); void GetShareMode(); void SetShareMode();
        void GetPropertyValue(); void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }

    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Fmt; public int Pid; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct PropVariant { [FieldOffset(0)] public short Vt; [FieldOffset(8)] public IntPtr Ptr; }

    public sealed class Device { public string Id; public string Name; public bool IsDefault; }

    public static class Devices
    {
        public static List<Device> List(bool input)
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            int flow = input ? 1 : 0;
            string def = null;
            IMMDevice d;
            if (en.GetDefaultAudioEndpoint(flow, 0, out d) == 0) d.GetId(out def);
            IMMDeviceCollection col;
            Marshal.ThrowExceptionForHR(en.EnumAudioEndpoints(flow, 1, out col));
            int n; col.GetCount(out n);
            var list = new List<Device>();
            for (int i = 0; i < n; i++)
            {
                IMMDevice dev; col.Item(i, out dev);
                string id; dev.GetId(out id);
                list.Add(new Device { Id = id, Name = FriendlyName(dev) ?? id, IsDefault = id == def });
            }
            return list;
        }

        static string FriendlyName(IMMDevice dev)
        {
            IPropertyStore store;
            if (dev.OpenPropertyStore(0, out store) != 0) return null;
            var key = new PropertyKey { Fmt = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Pid = 14 };
            PropVariant v;
            if (store.GetValue(ref key, out v) != 0 || v.Vt != 31) return null;
            return Marshal.PtrToStringUni(v.Ptr);
        }

        public static void SetDefault(string id)
        {
            var pc = (IPolicyConfig)new PolicyConfigClient();
            for (int role = 0; role < 3; role++) Marshal.ThrowExceptionForHR(pc.SetDefaultEndpoint(id, role));
        }
    }
}
'@
}

$isInput = $Flow -match '^(in|mic|input)'
$devices = [MyDeckAudio.Devices]::List($isInput)
$label = if ($isInput) { 'Microphone' } else { 'Speaker' }

switch ($Mode) {
    'list' { $devices | ForEach-Object { "{0}{1}" -f ($(if ($_.IsDefault) { '* ' } else { '  ' })), $_.Name } }
    'names' { $devices | ForEach-Object Name }
    'current' {
        $cur = $devices | Where-Object IsDefault | Select-Object -First 1
        if ($cur) { @{ value = $cur.Name; sub = $label } | ConvertTo-Json -Compress }
        else { @{ value = '—'; sub = "No $($label.ToLower())"; color = '#FF3D5A' } | ConvertTo-Json -Compress }
    }
    'next' {
        if ($devices.Count -lt 2) { throw "Only one active $($label.ToLower()) device." }
        $i = [array]::FindIndex([object[]]$devices, [Predicate[object]] { param($d) $d.IsDefault })
        $target = $devices[($i + 1) % $devices.Count]
        [MyDeckAudio.Devices]::SetDefault($target.Id)
        $target.Name
    }
    'set' {
        if (-not $Name.Trim()) { throw 'Type part of the device name.' }
        $target = $devices | Where-Object Name -eq $Name.Trim() | Select-Object -First 1
        if (-not $target) { $target = $devices | Where-Object { $_.Name -like "*$($Name.Trim())*" } | Select-Object -First 1 }
        if (-not $target) { throw "No active device matches '$Name'." }
        [MyDeckAudio.Devices]::SetDefault($target.Id)
        $target.Name
    }
}
