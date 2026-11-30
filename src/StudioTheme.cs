using System.Drawing;

namespace Polya {
    static class StudioTheme {
        public const int SmallRadius=6, ControlRadius=8, PanelRadius=12, CardRadius=16;
        public const int Inner=16, Section=24, Gutter=32;
        static Color Tone(string value) {return ColorTranslator.FromHtml(value);}
        static readonly Color Ink=Tone("#22221F"), Graphite=Tone("#363632"), Gray=Tone("#555550"),
            Muted=Tone("#74746C"), Rule=Tone("#DEDED8"), Stone=Tone("#ECECE8"),
            Mist=Tone("#F2F2EF"), Paper=Tone("#F8F7F4");
        public static readonly Color Navigation=Color.White, NavigationHover=Mist,
            NavigationActive=Stone, NavigationText=Gray, NavigationRule=Rule,
            Action=Graphite, ActionHover=Ink, Selection=Stone, Text=Ink, Secondary=Gray,
            Hint=Muted, Border=Rule, Hover=Mist, Background=Paper, Surface=Color.White,
            Toolbar=Mist, Logo=Tone("#22634A"), LogoGround=Tone("#E0EEE5");

        public enum Type { Caption, Label, Body, Section, Display }
        public static void Label(Graphics g,string text,RectangleF rect,Type type,Color color) {
            float size;
            switch(type) {
                case Type.Caption:size=12;break;
                case Type.Label:size=14;break;
                case Type.Body:size=16;break;
                case Type.Section:size=20;break;
                default:size=40;break;
            }
            Art.Label(g,text,rect.X,rect.Y,rect.Width,rect.Height,size,color,type!=Type.Caption&&type!=Type.Body);
        }
    }
}
