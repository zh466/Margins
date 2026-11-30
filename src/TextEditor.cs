using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Polya {
    public sealed class TextFormat {
        internal static readonly string[] Families={"Segoe UI","Arial","Calibri","Georgia","Consolas"};
        public string FontFamily {get;set;}
        public int FontSize {get;set;}
        public bool Bold {get;set;}
        public bool Italic {get;set;}
        public int Align {get;set;}
        public int List {get;set;}
        public float Spacing {get;set;}
        public string Ink {get;set;}
        public string Highlight {get;set;}
        public int Opacity {get;set;}
        public string Link {get;set;}
        [System.Web.Script.Serialization.ScriptIgnore]
        internal string Family {get{return Families.Contains(FontFamily)?FontFamily:Families[0];}}
        [System.Web.Script.Serialization.ScriptIgnore]
        internal int Size {get{return FontSize>=8&&FontSize<=144?FontSize:16;}}
        [System.Web.Script.Serialization.ScriptIgnore]
        internal float Leading {get{return Spacing>=1.1f&&Spacing<=2.0f?Spacing:1.44f;}}
        internal int Alpha {get{return Opacity>=10&&Opacity<=100?Opacity:100;}}
        internal TextFormat Copy(){return (TextFormat)MemberwiseClone();}
        internal FontStyle Style() {
            return (Bold?FontStyle.Bold:FontStyle.Regular)|(Italic?FontStyle.Italic:FontStyle.Regular)|
                (String.IsNullOrEmpty(Link)?FontStyle.Regular:FontStyle.Underline);
        }
        internal Color Foreground(Color fallback) {
            return Art.ColorOf(Ink,String.IsNullOrEmpty(Link)?fallback:Art.Purple);
        }
    }

    sealed partial class Workspace {
        FlowLayoutPanel textBar;
        ToolStripDropDown textMenu;
        TextFormat editingFormat;
        bool drawingTextBar;

        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr window,int message,IntPtr value,ref ParagraphFormat data);
        [StructLayout(LayoutKind.Sequential)]
        struct ParagraphFormat {
            public int Size,Mask;
            public ushort Numbering,Reserved;
            public int Indent,RightIndent,Offset;
            public short Alignment,Tabs;
            [MarshalAs(UnmanagedType.ByValArray,SizeConst=32)] public int[] TabStops;
            public int Before,After,LineSpacing;
            public short Style;
            public byte LineRule,Outline;
            public ushort ShadeWeight,ShadeStyle,Start,NumberStyle,NumberTab,BorderSpace,BorderWidth,Borders;
        }

        static Color PreviewTextColor(Color ink,Color paper,int opacity) {
            return Color.FromArgb((ink.R*opacity+paper.R*(100-opacity))/100,
                (ink.G*opacity+paper.G*(100-opacity))/100,(ink.B*opacity+paper.B*(100-opacity))/100);
        }
        void TextStyleChanged() {
            if(drawingTextBar||textInput==null)return;
            drawingTextBar=true;
            try {
                var editor=textInput;
                int start=editor.SelectionStart,length=editor.SelectionLength;
                var old=editor.Font;
                var current=new Font(editingFormat.Family,Math.Max(6,editingFormat.Size*surface.Board.Zoom*scale),editingFormat.Style(),GraphicsUnit.Pixel);
                editor.Font=current;editor.SelectAll();
                editor.SelectionFont=current;
                editor.SelectionColor=PreviewTextColor(editingFormat.Foreground(Art.Ink),editor.BackColor,editingFormat.Alpha);
                editor.SelectionBackColor=PreviewTextColor(Art.ColorOf(editingFormat.Highlight,editor.BackColor),editor.BackColor,editingFormat.Alpha);
                editor.SelectionAlignment=editingFormat.Align==1?HorizontalAlignment.Center:editingFormat.Align==2?HorizontalAlignment.Right:HorizontalAlignment.Left;
                var para=new ParagraphFormat {
                    Size=Marshal.SizeOf(typeof(ParagraphFormat)),Mask=0x100|0x20|0x8000|0x4000|0x2000|0x01|0x04,
                    Numbering=(ushort)(editingFormat.List==1?1:editingFormat.List==2?2:0),
                    Start=1,NumberStyle=0x200,NumberTab=300,
                    Offset=editingFormat.List==0?0:300,
                    LineRule=5,LineSpacing=(int)Math.Round(20*editingFormat.Leading/1.16f),
                    TabStops=new int[32]
                };
                SendMessage(editor.Handle,0x447,IntPtr.Zero,ref para);
                editor.Select(start,length);
                old.Dispose();RecordSession();
            } finally {drawingTextBar=false;}
        }

        sealed class FloatingTextBar : FlowLayoutPanel {
            public FloatingTextBar(){DoubleBuffered=true;}
            protected override void OnSizeChanged(EventArgs e) {
                base.OnSizeChanged(e);
                if(Width<=1||Height<=1)return;
                using(var outline=Art.Path(new RectangleF(0,0,Width,Height),StudioTheme.PanelRadius)) {
                    var old=Region;Region=new Region(outline);if(old!=null)old.Dispose();
                }
            }
            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);Art.Prepare(e.Graphics);
                Art.Round(e.Graphics,new RectangleF(.5f,.5f,Width-1,Height-1),StudioTheme.PanelRadius,Color.Transparent,Art.Line);
            }
        }

        bool TextFormatShortcut(KeyEventArgs e) {
            if(!e.Control||(e.KeyCode!=Keys.B&&e.KeyCode!=Keys.I))return false;
            bool bold=e.KeyCode==Keys.B;
            if(bold)editingFormat.Bold=!editingFormat.Bold;else editingFormat.Italic=!editingFormat.Italic;
            var button=textBar.Controls.OfType<Button>().First(b=>b.Text==(bold?"B":"I"));
            button.BackColor=(bold?editingFormat.Bold:editingFormat.Italic)?Art.Pale:StudioTheme.Toolbar;
            TextStyleChanged();e.SuppressKeyPress=true;return true;
        }

        void CreateTextBar() {
            textBar=new FloatingTextBar{WrapContents=false,Padding=new Padding(6,5,6,4),BackColor=StudioTheme.Toolbar,
                AccessibleName="Форматирование текста"};
            var family=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=108,Margin=new Padding(4,5,3,0),AccessibleName="Шрифт"};
            family.Items.AddRange(TextFormat.Families);family.SelectedItem=editingFormat.Family;
            family.SelectedIndexChanged+=(s,e)=>{editingFormat.FontFamily=(string)family.SelectedItem;TextStyleChanged();};
            var size=new NumericUpDown{Minimum=8,Maximum=144,Value=editingFormat.Size,Width=53,Margin=new Padding(3,5,3,0),AccessibleName="Размер шрифта"};
            size.ValueChanged+=(s,e)=>{editingFormat.FontSize=(int)size.Value;TextStyleChanged();};
            textBar.Controls.AddRange(new Control[]{family,size});
            AddTextToggle("B","Полужирный",()=>editingFormat.Bold,v=>editingFormat.Bold=v,FontStyle.Bold);
            AddTextToggle("I","Курсив",()=>editingFormat.Italic,v=>editingFormat.Italic=v,FontStyle.Italic);
            AddTextMenu("≡","Выравнивание",new[]{"По левому краю","По центру","По правому краю"},i=>editingFormat.Align=i);
            AddTextMenu("☷","Списки",new[]{"Обычный текст","Маркированный список","Нумерованный список"},i=>editingFormat.List=i);
            AddTextMenu("↕","Межстрочный интервал",new[]{"Компактный","Обычный","Полуторный","Двойной"},
                i=>editingFormat.Spacing=new[]{1.18f,1.44f,1.66f,2.0f}[i]);
            TextBarButton("↗","Ссылка на весь текст",OpenTextLinkMenu);
            AddTextMenu("A","Цвет текста",new[]{"По умолчанию","Угольный","Фиолетовый","Синий","Зелёный","Красный"},
                i=>editingFormat.Ink=new[]{"","#20212B","#5F43CD","#2766AC","#16836A","#BA3E60"}[i]);
            AddTextMenu("▰","Подсветка",new[]{"Без подсветки","Песочная","Мятная","Сиреневая","Розовая"},
                i=>editingFormat.Highlight=new[]{"","#FFF1BC","#CEF3D5","#E9DAFF","#FFDCEA"}[i]);
            AddTextMenu("◐","Непрозрачность",new[]{"100%","75%","50%","25%"},i=>editingFormat.Opacity=100-i*25);
            TextBarButton("✓","Готово · Ctrl+Enter",button=>FinishText(true));
            int width=textBar.Controls.Cast<Control>().Sum(c=>c.Width+c.Margin.Horizontal)+textBar.Padding.Horizontal+2;
            textBar.Size=new Size(Math.Min(width,ClientSize.Width-16),44);
            Controls.Add(textBar);PositionTextBar();textBar.BringToFront();
        }
        void PositionTextBar() {
            if(textBar==null||textInput==null)return;
            var at=new Point(Math.Max(8,Math.Min(textInput.Left,ClientSize.Width-textBar.Width-8)),Math.Max(5,textInput.Top-49));
            if(textBar.Location!=at)textBar.Location=at;
        }
        Button TextBarButton(string text,string title,Action<Button> run) {
            var button=new Button{Text=text,AccessibleName=title,Width=35,Height=32,Margin=new Padding(2,0,2,0),FlatStyle=FlatStyle.Flat,
                BackColor=StudioTheme.Toolbar,ForeColor=Art.Ink,Cursor=Cursors.Hand,Font=Font,TabStop=false};
            button.FlatAppearance.BorderSize=0;button.FlatAppearance.MouseOverBackColor=Art.Sidebar;
            button.Click+=(s,e)=>run(button);tips.SetToolTip(button,title);textBar.Controls.Add(button);
            return button;
        }
        void AddTextToggle(string text,string title,Func<bool> get,Action<bool> set,FontStyle style) {
            var button=TextBarButton(text,title,b=>{
                set(!get());b.BackColor=get()?Art.Pale:StudioTheme.Toolbar;TextStyleChanged();textInput.Focus();
            });
            var font=new Font(Font,style);
            button.Font=font;button.Disposed+=(s,e)=>font.Dispose();
            button.BackColor=get()?Art.Pale:StudioTheme.Toolbar;
        }
        ToolStripDropDown TextDropDown() {
            if(textMenu!=null){textMenu.Dispose();textMenu=null;}
            textMenu=new ToolStripDropDown{BackColor=Art.White,ForeColor=Art.Ink};
            return textMenu;
        }
        void AddTextMenu(string text,string title,string[] options,Action<int> set) {
            TextBarButton(text,title,button=>{
                var menu=TextDropDown();
                for(int i=0;i<options.Length;i++) {
                    int index=i;
                    menu.Items.Add(options[i],null,(s,e)=>{
                        if(textInput==null)return;
                        set(index);TextStyleChanged();textInput.Focus();
                    });
                }
                menu.Show(button,new Point(0,button.Height+4));
            });
        }
        void OpenTextLinkMenu(Button button) {
            var menu=TextDropDown();
            var input=new ToolStripTextBox{Text=editingFormat.Link??"",Width=250,AccessibleName="Адрес ссылки"};
            var apply=new ToolStripMenuItem("Применить");
            Action save=()=>{
                string value=input.Text.Trim();
                Uri address;
                if(value.Length>0&&!Dialogs.Url(value,out address)) {
                    apply.Text="Введите полный адрес http:// или https://";
                    return;
                }
                editingFormat.Link=value.Length==0?null:value;
                menu.Close();TextStyleChanged();textInput.Focus();
            };
            apply.Click+=(s,e)=>save();
            input.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;save();}};
            menu.Items.Add(input);menu.Items.Add(apply);
            if(!String.IsNullOrEmpty(editingFormat.Link))
                menu.Items.Add("Убрать ссылку",null,(s,e)=>{input.Text="";save();});
            menu.Show(button,new Point(0,button.Height+4));input.Focus();input.SelectAll();
        }
    }
}
