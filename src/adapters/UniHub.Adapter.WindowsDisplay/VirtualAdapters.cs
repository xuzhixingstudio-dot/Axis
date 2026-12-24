using System.Runtime.InteropServices;
using System.Text;

namespace UniHub.Adapter.WindowsDisplay;

// An installed GameViewer adapter need not have a connected target. Never invent a screen for it.
internal static class VirtualAdapters
{
    private const string DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}";
    private const uint PresentByClass = 0x300;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_List_Size(out uint size, string filter, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_List(string filter, [Out] char[] ids, uint size, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Locate_DevNode(out uint node, string id, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_DevNode_Registry_Property(uint node, uint property, out uint type,
        [Out] byte[] buffer, ref uint size, uint flags);

    public static string[] Read()
    {
        if (CM_Get_Device_ID_List_Size(out var size, DisplayClass, PresentByClass) != 0) return [];
        var ids = new char[size];
        if (CM_Get_Device_ID_List(DisplayClass, ids, size, PresentByClass) != 0) return [];
        var names = new List<string>();
        foreach (string id in new string(ids).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (CM_Locate_DevNode(out uint node, id, 0) != 0) continue;
            byte[] buffer = new byte[1024];
            uint length = (uint)buffer.Length;
            if (CM_Get_DevNode_Registry_Property(node, 1, out _, buffer, ref length, 0) != 0) continue;
            var name = Encoding.Unicode.GetString(buffer, 0, (int)length).TrimEnd('\0');
            if (Codec.IsVirtual(name, 0)) names.Add(name);
        }
        return names.ToArray();
    }
}
