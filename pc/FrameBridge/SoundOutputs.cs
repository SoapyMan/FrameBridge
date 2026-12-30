using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FrameBridge;

// Windows' sound outputs through Core Audio. Choosing the default one has no
// public call: IPolicyConfig is what the system's own sound settings use, the
// same since Windows 7.
sealed class SoundOutputs : ISoundOutputs
{
    // The driver's name, which renaming a device leaves alone.
    const string HeadsetDriver = "Steam Streaming Speakers";
    const int Render = 0, Active = 1, ReadOnly = 0, WideString = 31;

    static T? Try<T>(Func<T?> call)
    {
        try
        {
            return call();
        }
        catch (Exception error) when (error is COMException or InvalidCastException or ArgumentException or FileNotFoundException)
        {
            return default; // no such device, or no sound service
        }
    }

    static T? With<T>(Func<IMMDeviceEnumerator, T?> call) => Try(() =>
    {
        var devices = (IMMDeviceEnumerator)new DeviceEnumerator();
        try
        {
            return call(devices);
        }
        finally
        {
            Marshal.ReleaseComObject(devices);
        }
    });

    public string? Default(SoundRole role) => With(devices =>
        devices.GetDefaultAudioEndpoint(Render, (int)role, out var device) == 0 ? device.GetId() : null);

    public bool Usable(string id) => With(devices => devices.GetDevice(id).GetState() == Active);

    public bool IsHeadset(string id) => With(devices =>
    {
        var key = new PropertyKey { Set = new Guid("026e516e-b814-414b-83cd-856d6fef4822"), Id = 2 }; // the interface's name
        devices.GetDevice(id).OpenPropertyStore(ReadOnly).GetValue(ref key, out var value);
        try
        {
            return value.Type == WideString && Marshal.PtrToStringUni(value.Pointer) == HeadsetDriver;
        }
        finally
        {
            PropVariantClear(ref value);
        }
    });

    public bool SetDefault(SoundRole role, string id)
    {
        var result = Try<int?>(() =>
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            try
            {
                return policy.SetDefaultEndpoint(id, (int)role);
            }
            finally
            {
                Marshal.ReleaseComObject(policy);
            }
        });
        if (result != 0)
        {
            Log.Write($"sound ({role}): Windows didn't switch ({(result is { } code ? "0x" + code.ToString("x8") : "no such call")})");
        }
        return result == 0;
    }

    public bool SteamVrRuns
    {
        get
        {
            var servers = Process.GetProcessesByName("vrserver");
            foreach (var server in servers)
            {
                server.Dispose();
            }
            return servers.Length > 0;
        }
    }

    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref PropVariant value);

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey
    {
        public Guid Set;
        public int Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropVariant
    {
        public ushort Type;
        ushort reserved1_, reserved2_, reserved3_;
        public IntPtr Pointer;
        IntPtr more_;
    }

    [ComImport, Guid("bcde0395-e52f-467c-8e3d-c4579291692e")]
    class DeviceEnumerator { }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    class PolicyConfigClient { }

    [ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        IMMDevice GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id);
    }

    [ComImport, Guid("d666063f-1587-4e43-81f1-b948e807363f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        void Activate();
        IPropertyStore OpenPropertyStore(int access);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetId();
        int GetState();
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        int GetCount();
        PropertyKey GetAt(int index);
        void GetValue(ref PropertyKey key, out PropVariant value);
    }

    // The calls before SetDefaultEndpoint only hold its place in the table.
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        void GetMixFormat();
        void GetDeviceFormat();
        void ResetDeviceFormat();
        void SetDeviceFormat();
        void GetProcessingPeriod();
        void SetProcessingPeriod();
        void GetShareMode();
        void SetShareMode();
        void GetPropertyValue();
        void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
}
