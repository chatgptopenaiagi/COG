using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace Cog;

public sealed class PrivateClipboard
{
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    private uint owned;
    public static DataObject Payload(string text)
    {
        var data=new DataObject();
        data.SetText(text,TextDataFormat.UnicodeText);
        // Windows clipboard formats for opting out of history and cloud sync.
        foreach(var name in new[]{"ExcludeClipboardContentFromMonitorProcessing","CanIncludeInClipboardHistory","CanUploadToCloudClipboard"})
            data.SetData(name,new MemoryStream(new byte[4]),false);
        return data;
    }
    public void Write(string text)
    {
        Clipboard.SetDataObject(Payload(text),true);
        owned=GetClipboardSequenceNumber();
    }
    public string? ReadOwned() => owned!=0 && GetClipboardSequenceNumber()==owned && Clipboard.ContainsText()?Clipboard.GetText():null;
    public void Clear()
    {
        try{if(owned!=0 && GetClipboardSequenceNumber()==owned)Clipboard.Clear();}
        finally{owned=0;}
    }
}
