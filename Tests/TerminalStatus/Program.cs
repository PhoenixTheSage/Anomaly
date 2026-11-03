using System;
using ClientPlugin.RichHud;
using VRageMath;
public struct ServerFormat
{
    public Color Color; public float Size; public int Font;
    public ServerFormat WithColor(Color color) => new ServerFormat { Color=color,Size=Size,Font=Font };
}
public class ServerLabel { public ServerFormat Format {get;set;} }
public class ServerControl { public ServerLabel Element {get;set;} = new ServerLabel { Format=new ServerFormat {Size=.8f,Font=3} }; }
static class Program
{
    static void Main()
    {
        var control=new ServerControl();
        TerminalStatusStyle.Apply(control,Color.Yellow);
        if(control.Element.Format.Color!=Color.Yellow||control.Element.Format.Size!=.8f||control.Element.Format.Font!=3)throw new Exception("Server glyph styling changed unrelated font fields");
        bool rejected=false;try{TerminalStatusStyle.Apply(new object(),Color.Yellow);}catch(NotSupportedException){rejected=true;}
        if(!rejected)throw new Exception("Unsupported Master contract silently lost color");
        Console.WriteLine("PASS server-owned label color, font/size preservation and unsupported-contract detection");
    }
}
