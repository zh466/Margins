using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace Polya {
    sealed partial class Workspace {
        static readonly string[] ToolIds={"hand","select","rect","diamond","ellipse","arrow","line","pen","text","note","eraser","pixel"};
        static readonly string[] ToolNames={"Рука · H","Выделение · V / 1","Прямоугольник · R / 2","Ромб · D / 3",
            "Эллипс · O / 4","Стрелка · A / 5","Линия · L / 6","Перо · P / 7","Текст · T / 8","Заметка · N / 9","Ластик объектов · E","Пиксельный ластик · Shift+E"};
        static readonly string[] ToolKeys={"H","V","R","D","O","A","L","P","T","N","E",null};
        static readonly string[] Fills={"","#EEE7FF","#F9DFE9","#DDF4EB","#E1EEFE","#FFF1C3"};
        static readonly string[] NoteFills={"#FFFFFF","#EEE7FF","#F9DFE9","#DDF4EB","#E1EEFE","#FFF1C3"};
        RectangleF strip;
        float ToolStripStep() {return Math.Max(25,Math.Min(37,(screenW-140)/14f));}
        float ToolStripWidth() {return ToolStripStep()*14+25;}
        void DrawToolStrip(Graphics g) {
            float step=ToolStripStep();
            float width=ToolStripWidth();
            strip=R((screenW-width)/2,15,width,45);
            Art.Round(g,strip,StudioTheme.PanelRadius,StudioTheme.Toolbar,Art.Line);
            Target(strip,()=>{});
            Func<int,RectangleF> slot=index=>R(strip.X+6+index*step+(index>0?6:0),strip.Y+5,step-2,35);
            // The separator keeps the tool lock distinct from drawing modes.
            ToolGlyph(g,slot(0),surface.KeepTool?"lock":"unlock","Сохранять инструмент активным · Q",null,
                ()=>surface.KeepTool=!surface.KeepTool,surface.KeepTool);
            Art.Stroke(g,Art.Line,1,strip.X+step+8,strip.Y+11,strip.X+step+8,strip.Bottom-11);
            for(int i=0;i<ToolIds.Length;i++) {
                string id=ToolIds[i];
                ToolGlyph(g,slot(i+1),id=="pixel"?"pixel":id,ToolNames[i],step>=32?ToolKeys[i]:null,()=>ChooseTool(id,true),surface.Tool==id);
            }
            Art.Stroke(g,Art.Line,1,slot(13).X-2,strip.Y+12,slot(13).X-2,strip.Bottom-12);
            ToolGlyph(g,slot(13),"more","Дополнительные инструменты",null,()=>TogglePopup("more"),popup=="more"||surface.Tool=="link");
            var options=R(18,77,41,40);
            Button(g,options,"background",null,()=>TogglePopup("background"),"Фон доски",active:popup=="background");
        }
        void ToolGlyph(Graphics g,RectangleF r,string icon,string name,string key,Action action,bool selected) {
            if(selected||Hover(r)) Art.Round(g,r,StudioTheme.ControlRadius,selected?Art.Purple:Art.Sidebar);
            Art.Icon(g,icon,r.X+(r.Width-17)/2,r.Y+7,17,selected?Art.White:Art.Ink);
            if(key!=null) Art.Label(g,key,r.Right-11,r.Bottom-12,9,10,8,selected?Art.White:Art.Muted,false,StringAlignment.Center);
            Target(r,action,name);
        }
        void DrawToolOptions(Graphics g) {
            var current=surface.Tool=="select"?surface.Selected:null;
            string kind=current==null?surface.Tool:current.Kind;
            if(current!=null&&kind=="diagram") {
                if(popup!="background"&&popup!="main"&&popup!="boards")DrawDiagramOptions(g,current);
                return;
            }
            if(current!=null&&kind=="image") {
                if(popup!="background"&&popup!="main"&&popup!="boards") {
                    var boxImage=R(14,73,219,122);
                    PopupBase(g,boxImage,"Изображение");
                    Button(g,R(25,118,196,33),null,current.RemoveWhite?"Вернуть фон":"Убрать белый фон",
                        ()=>surface.Style(m=>m.RemoveWhite=!m.RemoveWhite),active:current.RemoveWhite);
                    RailIcon(g,R(25,157,37,31),"logo","Дублировать",DuplicateSelected,false);
                    RailIcon(g,R(69,157,37,31),"trash","Удалить",surface.Delete,false);
                }
                return;
            }
            bool outline=Surface.Outline(kind), note=kind=="note", graph=kind=="graph";
            if(!outline&&!note&&!graph&&current==null) return;
            bool pressure=kind=="pen"&&current==null;
            var box=R(14,73,219,outline?(Surface.Shape(kind)?312:254)+(pressure?50:0):current!=null?note||graph?159:99:105);
            if(popup=="background"||popup=="main"||popup=="boards") return;
            PopupBase(g,box,current==null?"Настройки инструмента":"Свойства объекта");
            float y=box.Y+37;
            if(outline||note||graph) {
                string value=note?(current==null?surface.NoteColor:current.Color):(current==null?surface.Color:current.Color);
                value=value??surface.Color;
                Palette(g,box.X,y,note?"Цвет заметки":"Обводка",note?NoteFills:swatches,value,chosen=>{
                    if(note&&String.IsNullOrEmpty(chosen)) return;
                    if(current!=null) surface.Style(m=>m.Color=chosen);
                    else if(note) surface.NoteColor=chosen;
                    else surface.Color=chosen;
                });
                y+=58;
            }
            if(Surface.Shape(kind)) {
                Palette(g,box.X,y,"Заливка",Fills,current==null?surface.Fill:current.Fill??"",chosen=>{
                    if(current!=null) surface.Style(m=>m.Fill=chosen);else surface.Fill=chosen;
                });
                y+=58;
            }
            if(outline) {
                SettingLabel(g,"Толщина",box.X,y);
                var weights=new[]{1.5f,2.5f,5f,9f};
                for(int i=0;i<weights.Length;i++) {
                    float weight=weights[i];var r=R(box.X+12+i*48,y+22,43,27);
                    OptionBase(g,r,Math.Abs((current==null?surface.Weight:current.Size)-weight)<.2);
                    Art.Stroke(g,Art.Ink,weight,r.X+10,r.Y+13,r.Right-10,r.Y+13);
                    Target(r,()=>{if(current!=null)surface.Style(m=>m.Size=weight);else surface.Weight=weight;},"Толщина "+weight);
                }
                y+=57;
                SettingLabel(g,"Тип штриха",box.X,y);
                string[] styles={"","dash","dot"},names={"Сплошной","Штрихи","Точки"};
                for(int i=0;i<3;i++) {
                    string style=styles[i];var r=R(box.X+12+i*65,y+21,60,24);
                    OptionBase(g,r,(current==null?surface.Dash:current.Dash??"")==style);
                    using(var pen=Art.Pen(Art.Ink,2)) {
                        if(style=="dash")pen.DashStyle=System.Drawing.Drawing2D.DashStyle.Dash;
                        if(style=="dot")pen.DashStyle=System.Drawing.Drawing2D.DashStyle.Dot;
                        g.DrawLine(pen,r.X+12,r.Y+12,r.Right-12,r.Y+12);
                    }
                    Target(r,()=>{if(current!=null)surface.Style(m=>m.Dash=style);else surface.Dash=style;},names[i]);
                }
                y+=50;
                if(pressure) {
                    SettingLabel(g,"Толщина от нажима",box.X,y);
                    Button(g,R(box.X+12,y+21,90,25),null,"От нажима",()=>SetPenPressure(true),active:tablet.Pressure);
                    Button(g,R(box.X+108,y+21,93,25),null,"Постоянная",()=>SetPenPressure(false),active:!tablet.Pressure);
                    y+=50;
                }
                DrawOpacity(g,box.X,y,current);
                y+=54;
            }
            if(current!=null) {
                bool editable=kind=="heading"||kind=="text"||kind=="note"||kind=="link"||kind=="graph"||kind=="trig"||kind=="frame"||kind=="task";
                var actions=R(box.X,y-1,box.Width,43);
                if(outline) {Art.Round(g,actions,11,Art.White,Art.Line);Target(actions,()=>{});}
                if(editable) RailIcon(g,R(box.X+12,y,37,34),"edit","Редактировать",()=>EditMark(surface.Selected),false);
                RailIcon(g,R(box.X+55,y,37,34),"logo","Дублировать · Ctrl+D",DuplicateSelected,false);
                RailIcon(g,R(box.X+97,y,37,34),"trash","Удалить · Del",surface.Delete,false);
            }
        }
        void DrawDiagramOptions(Graphics g,Mark item) {
            bool circuit=DiagramEdit.IsCircuit(item),points=DiagramEdit.HasPoints(item),measure=DiagramEdit.HasMeasurements(item);
            var box=R(14,73,219,circuit?199:214);
            PopupBase(g,box,circuit?"Электрическая цепь":"Чертёж");
            Art.Label(g,points?"Перетащите вершину":item.Title,box.X+12,box.Y+35,195,22,12,Art.Muted);
            if(!circuit)Palette(g,box.X,box.Y+62,"Линии",DiagramSwatches,String.IsNullOrEmpty(item.Color)?"#253345":item.Color,
                chosen=>surface.Style(m=>m.Color=chosen));
            float y=box.Y+(circuit?60:121);
            Button(g,R(box.X+11,y,96,30),null,"Подписи",()=>surface.Style(m=>m.Labels=!(m.Labels??true)),active:item.Labels??true);
            if(measure)Button(g,R(box.X+111,y,97,30),null,"Замеры",()=>surface.Style(m=>m.Measurements=!m.Measurements),active:item.Measurements);
            Button(g,R(box.X+11,y+42,circuit?196:119,32),"edit",circuit?"Компоненты":"Правка",()=>EditMark(surface.Selected));
            if(!circuit) {
                RailIcon(g,R(box.X+130,y+41,37,34),"logo","Дублировать",DuplicateSelected,false);
                RailIcon(g,R(box.X+171,y+41,37,34),"trash","Удалить",surface.Delete,false);
            } else {
                RailIcon(g,R(box.X+11,y+81,37,34),"logo","Дублировать",DuplicateSelected,false);
                RailIcon(g,R(box.X+56,y+81,37,34),"trash","Удалить",surface.Delete,false);
            }
        }
        static readonly string[] DiagramSwatches={"#253345","#5F43CD","#167F76","#2766AC","#BA3E60","#C56A1B"};
        void DuplicateSelected() {
            if(surface.Selected==null) return;
            var next=surface.Selected.Copy();next.X+=24;next.Y+=24;surface.Add(next);
        }
        void SettingLabel(Graphics g,string title,float x,float y) {Art.Label(g,title,x+12,y,192,20,12,Art.Muted);}
        void OptionBase(Graphics g,RectangleF r,bool active) { Art.Round(g,r,7,active?Art.Pale:Hover(r)?Art.Sidebar:StudioTheme.Background); }
        void Palette(Graphics g,float x,float y,string title,string[] colors,string value,Action<string> use) {
            SettingLabel(g,title,x,y);
            for(int i=0;i<colors.Length;i++) {
                string color=colors[i];var r=R(x+12+i*28,y+23,24,26);
                Art.Round(g,r,7,Hover(r)?Art.Pale:Art.White,color==value?Art.Purple:Art.Line);
                var inner=R(r.X+3,r.Y+3,18,20);
                if(String.IsNullOrEmpty(color)) {
                    Art.Round(g,inner,4,Art.White,Art.Line);
                    for(int row=0;row<3;row++) for(int col=0;col<3;col++)
                        if((row+col)%2==0)Art.Fill(g,Art.Line,R(inner.X+1+col*5.5f,inner.Y+1+row*6,5.5f,6));
                } else Art.Round(g,inner,5,Art.ColorOf(color,Art.Purple));
                Target(r,()=>use(color),String.IsNullOrEmpty(color)?"Прозрачный":color);
            }
            var custom=R(x+12+colors.Length*28,y+23,24,26);
            bool picked=!String.IsNullOrEmpty(value)&&Array.IndexOf(colors,value)<0;
            Art.Round(g,custom,6,Hover(custom)?Art.Pale:Art.White,picked?Art.Ink:Art.Line);
            if(picked)Art.Round(g,R(custom.X+3,custom.Y+3,18,20),4,Art.ColorOf(value,Art.Ink));
            else Art.Icon(g,"plus",custom.X+5,custom.Y+6,14,Art.Ink);
            Target(custom,()=>PickCustomColor(title,value,use),"Свой цвет · "+title);
        }

        Action<int> opacityApply;
        RectangleF opacityTrack;
        int opacityPreview;
        void SetOpacityPointer(float x) {
            opacityPreview=10+(int)Math.Round(90*Math.Max(0,Math.Min(1,(x-opacityTrack.Left)/opacityTrack.Width)));
            Invalidate();
        }
        void DrawOpacity(Graphics g,float x,float y,Mark selected) {
            int value=opacityApply!=null?opacityPreview:selected==null?surface.Opacity:selected.Opacity??100;
            SettingLabel(g,"Непрозрачность   "+value+"%",x,y);
            var track=R(x+17,y+30,181,4);
            float knob=track.Left+track.Width*(value-10)/90f;
            Art.Round(g,track,2,Art.Line);
            if(knob>track.Left)Art.Round(g,R(track.Left,track.Top,knob-track.Left,track.Height),2,Art.Purple);
            Art.Dot(g,Art.Purple,knob,track.Top+2,6);
            var hit=R(track.Left-7,y+21,track.Width+14,28);
            Target(hit,()=>{
                opacityTrack=track;
                opacityApply=next=>{
                    if(selected==null)surface.Opacity=next;
                    else if(surface.Selected==selected&&(selected.Opacity??100)!=next)surface.Style(m=>m.Opacity=next);
                };
                SetOpacityPointer(pointer.X);Capture=true;
            },"Непрозрачность · перетащите ползунок");
        }

        void PickCustomColor(string title,string initial,Action<string> use) {
            var sheet=new Sheet(title+" · свой цвет","Введите HEX или настройте каналы RGB",350,308);
            Color start=Art.ColorOf(initial,Art.Ink);
            var hex=sheet.Field(FormatColor(start),22,100,171);
            hex.AccessibleName="HEX цвета";
            var sample=sheet.Put(new DiagramPane{BackColor=Art.White},205,99,120,33);
            Color preview=start;
            sample.Render=(g,r)=>Art.Round(g,new RectangleF(1,1,r.Width-2,r.Height-2),6,preview,Art.Line);
            string[] names={"Красный","Зелёный","Синий"};
            int[] channels={start.R,start.G,start.B};
            var sliders=new TrackBar[3];
            bool updating=false;
            for(int i=0;i<sliders.Length;i++) {
                sheet.Caption(names[i],22,146+i*33,87);
                sliders[i]=sheet.Put(new TrackBar{Maximum=255,Value=channels[i],TickStyle=TickStyle.None,AutoSize=false,
                    SmallChange=1,LargeChange=16,AccessibleName=names[i]},108,146+i*33,216,25);
            }
            foreach(var slider in sliders)slider.ValueChanged+=(s,e)=>{
                if(updating)return;
                updating=true;
                preview=Color.FromArgb(sliders[0].Value,sliders[1].Value,sliders[2].Value);
                hex.Text=FormatColor(preview);sample.Invalidate();
                updating=false;
            };
            hex.TextChanged+=(s,e)=>{
                if(updating)return;
                Color parsed;
                if(!ParseColor(hex.Text,out parsed))return;
                updating=true;preview=parsed;
                sliders[0].Value=parsed.R;sliders[1].Value=parsed.G;sliders[2].Value=parsed.B;
                sample.Invalidate();updating=false;
            };
            sheet.Footer("Применить",()=>{
                Color parsed;
                return ParseColor(hex.Text,out parsed)||sheet.Error("Введите шесть знаков HEX, например #245E99.");
            });
            sheet.OnBoard(this,result=>{if(result==DialogResult.OK){use(FormatColor(preview));Invalidate();}});
        }
        static string FormatColor(Color color) {return "#"+color.R.ToString("X2")+color.G.ToString("X2")+color.B.ToString("X2");}
        static bool ParseColor(string text,out Color color) {
            string value=(text??"").Trim().TrimStart('#');
            int rgb;
            color=Color.Empty;
            if(value.Length!=6||!Int32.TryParse(value,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out rgb))return false;
            color=Color.FromArgb(unchecked((int)0xff000000)|rgb);return true;
        }

        void DrawToolPopup(Graphics g) {
            if(popup=="more") {
                var more=R(strip.Right-274,strip.Bottom+9,274,220);
                PopupBase(g,more,"На доску");
                PopupRow(g,R(more.X+7,more.Y+38,261,32),"image","Вставить фото или видео · ⇧9",AddWorksheet);
                PopupRow(g,R(more.X+7,more.Y+73,261,32),"frame","Добавить кадр · F",AddFrame);
                PopupRow(g,R(more.X+7,more.Y+108,261,32),"link","Встроенная страница",OpenPageEntry);
                PopupRow(g,R(more.X+7,more.Y+143,261,32),"spark","Ровные контуры · ⇧X  "+(surface.Tidy?"✓":"○"),ToggleTidy,true);
                PopupRow(g,R(more.X+7,more.Y+178,261,32),"laser","Лазерная указка · G",()=>ChooseTool("laser",true));
                return;
            }
            if(popup!="background"&&popup!="main"&&popup!="boards") return;
            var box=R(14,60,258,166);
            PopupBase(g,box,"Фон доски");
            Palette(g,box.X,box.Y+35,"Цвет фона",new[]{"#FFFFFF","#F8F9FB","#FFF8E7","#EDF7F3","#EBF3FB","#F3ECFA"},
                surface.Board.Background??"#FFFFFF",chosen=>{surface.Board.Background=chosen;MarkSettings();});
            SettingLabel(g,"Разметка",box.X,box.Y+93);
            string[] ids={"none","dots","grid","ruled"},names={"Чистый","Точки","Клетка","Линии"};
            for(int i=0;i<4;i++) {
                string id=ids[i];var option=R(box.X+7+i*61,box.Y+120,59,33);
                OptionBase(g,option,(surface.Board.Pattern??"grid")==id);
                Art.Label(g,names[i],option.X+2,option.Y,option.Width-4,option.Height,12,Art.Ink,true,StringAlignment.Center);
                Target(option,()=>{surface.Board.Pattern=id;MarkSettings();},names[i]);
            }
        }
    }
}
