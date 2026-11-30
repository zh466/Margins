using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Polya {
    sealed partial class Workspace {
        const float LibraryRail=208;
        const float FileRow=56, FileStart=292;
        int libraryFocus=-1;

        void OpenSubject(string subject) {librarySubject=subject;Navigate(ScreenPage.Files);}
        RecentFile[] VisibleFiles() {
            return page==ScreenPage.Subjects?recent.ToArray():recent.Where(f=>f.Subjects.Contains(librarySubject)).ToArray();
        }
        int VisibleFileCount() {return Math.Max(1,(int)((screenH-FileStart-48)/FileRow));}
        void ScrollLibrary(int delta) {
            fileOffset=Math.Max(0,Math.Min(Math.Max(0,VisibleFiles().Length-VisibleFileCount()),fileOffset-Math.Sign(delta)));
            libraryFocus=-1;
            Invalidate();
        }
        protected override bool ProcessDialogKey(Keys keyData) {
            if(page!=ScreenPage.Board&&hits.Count>0) {
                var key=keyData&Keys.KeyCode;
                if(key==Keys.Tab||key==Keys.Down||key==Keys.Up) {
                    int direction=key==Keys.Up||(keyData&Keys.Shift)!=0?-1:1;
                    libraryFocus=libraryFocus<0?(direction>0?0:hits.Count-1):(libraryFocus+direction+hits.Count)%hits.Count;
                    Invalidate();return true;
                }
                if(key==Keys.Enter&&libraryFocus>=0&&libraryFocus<hits.Count) {
                    hits[libraryFocus].Action();return true;
                }
            }
            return base.ProcessDialogKey(keyData);
        }
        void DrawLibrary(Graphics g) {
            Art.Fill(g,StudioTheme.Background,R(0,0,screenW,screenH));
            Art.Fill(g,StudioTheme.Navigation,R(0,0,LibraryRail,screenH));
            Art.Round(g,R(20,24,36,36),StudioTheme.ControlRadius,StudioTheme.LogoGround);
            Art.Icon(g,"logo",26,30,24,StudioTheme.Logo);
            StudioTheme.Label(g,"Margins Studio",R(65,24,135,36),StudioTheme.Type.Label,Art.Ink);
            Art.Stroke(g,Art.Line,1,LibraryRail,0,LibraryRail,screenH);
            LibraryNav(g,88,"other","Библиотека",page==ScreenPage.Subjects,()=>Navigate(ScreenPage.Subjects));
            LibraryNav(g,132,"open","Открыть тетрадь",false,OpenNotebook);
            Art.Stroke(g,StudioTheme.NavigationRule,1,20,195,LibraryRail-20,195);
            StudioTheme.Label(g,"Предметы",R(24,210,144,24),StudioTheme.Type.Caption,StudioTheme.NavigationText);
            for(int i=0;i<Seed.Subjects.Length;i++) {
                string subject=Seed.Subjects[i];
                LibraryNav(g,244+i*44,subject,Seed.Subject(subject),page==ScreenPage.Files&&subject==librarySubject,()=>OpenSubject(subject));
            }
            Art.Stroke(g,StudioTheme.NavigationRule,1,20,screenH-86,LibraryRail-20,screenH-86);
            LibraryNav(g,screenH-68,"arrow","Текущая доска",false,()=>Navigate(ScreenPage.Board));

            float w=Math.Min(1120,screenW-LibraryRail-StudioTheme.Gutter*2);
            float x=LibraryRail+(screenW-LibraryRail-w)/2;
            bool home=page==ScreenPage.Subjects;
            var hero=R(x,32,w,176);
            Art.Round(g,hero,StudioTheme.CardRadius,StudioTheme.Toolbar,Art.Line);
            float heroX=x+StudioTheme.Section;
            StudioTheme.Label(g,home?"Учебная библиотека":Seed.Subject(librarySubject),R(heroX,48,w-48,54),StudioTheme.Type.Display,Art.Ink);
            StudioTheme.Label(g,home?"Выберите предмет или продолжите работу с открытой тетрадью.":"Создайте тетрадь, начните с примера или откройте сохранённый файл.",
                R(heroX,106,w-48,28),StudioTheme.Type.Body,Art.Muted);
            if(home) {
                Button(g,R(heroX,150,200,36),"arrow","Продолжить на доске",()=>Navigate(ScreenPage.Board),"К текущей доске",true);
                Button(g,R(heroX+212,150,172,36),"open","Открыть тетрадь",OpenNotebook,"Открыть файл · Ctrl+O");
            } else {
                Button(g,R(heroX,150,158,36),"plus","Новая тетрадь",()=>NewForSubject(false),"Новая тетрадь",true);
                Button(g,R(heroX+170,150,174,36),"open","Открыть тетрадь",OpenNotebook,"Открыть файл · Ctrl+O");
            }

            float gap=StudioTheme.Section, listWidth=Math.Max(238,Math.Min(412,w*.38f)), deckWidth=w-listWidth-gap;
            StudioTheme.Label(g,home?"Предметы":"Учебные материалы",R(x,232,deckWidth,32),StudioTheme.Type.Section,Art.Ink);
            if(home) {
                float cardWidth=(deckWidth-StudioTheme.Inner)/2;
                for(int i=0;i<Seed.Subjects.Length;i++) {
                    string subject=Seed.Subjects[i];
                    SubjectTile(g,R(x+(i%2)*(cardWidth+StudioTheme.Inner),276+(i/2)*144,cardWidth,128),
                        subject,Seed.Subject(subject),SubjectToolSummary(subject),()=>OpenSubject(subject));
                }
            } else {
                SubjectTile(g,R(x,276,deckWidth,128),librarySubject,"Учебный пример",SubjectToolSummary(librarySubject),()=>NewForSubject(true));
            }
            DrawRecents(g,x+deckWidth+gap,listWidth,home);
            if(libraryFocus>=0&&libraryFocus<hits.Count) {
                var focus=hits[libraryFocus].Rect;focus.Inflate(2,2);
                Art.Round(g,focus,StudioTheme.ControlRadius,Color.Transparent,Art.Purple);
            }
        }
        static string SubjectToolSummary(string subject) {
            switch(subject) {
                case "math":return "Графики и геометрия";
                case "physics":return "Схемы и формулы";
                case "russian":return "Правила и орфография";
                default:return "Свободные заметки";
            }
        }
        void LibraryNav(Graphics g,float y,string icon,string title,bool selected,Action action) {
            var row=R(12,y,LibraryRail-24,40);
            if(selected||Hover(row)) Art.Round(g,row,StudioTheme.ControlRadius,selected?StudioTheme.NavigationActive:StudioTheme.NavigationHover);
            var color=selected?Art.Ink:StudioTheme.NavigationText;
            if(selected) Art.Round(g,R(row.X,row.Y+10,3,20),2,Art.Purple);
            Art.Icon(g,icon,row.X+12,row.Y+10,20,color);
            StudioTheme.Label(g,title,R(row.X+40,row.Y,row.Width-44,row.Height),StudioTheme.Type.Label,color);
            Target(row,action,title);
        }
        void SubjectTile(Graphics g,RectangleF r,string subject,string title,string summary,Action action) {
            var accent=SubjectFg(subject);
            Art.Round(g,r,StudioTheme.CardRadius,Hover(r)?StudioTheme.Toolbar:Art.White,Hover(r)?accent:Art.Line);
            var thumb=R(r.X+12,r.Y+12,r.Width-24,60);
            Art.Round(g,thumb,StudioTheme.ControlRadius,SubjectBg(subject));
            float cx=thumb.X+thumb.Width/2, cy=thumb.Y+thumb.Height/2;
            for(int i=-3;i<=3;i++) for(int j=-1;j<=1;j++)
                Art.Dot(g,Color.FromArgb(44,accent),cx+i*16,cy+j*16,1);
            if(subject=="math") {
                Art.Stroke(g,accent,1,cx-38,cy+14,cx+39,cy+14);
                Art.Stroke(g,accent,1,cx-26,cy+20,cx-26,cy-22);
                using(var pen=Art.Pen(accent,2.4f))
                    g.DrawBezier(pen,cx-36,cy-5,cx-17,cy+31,cx+10,cy+27,cx+35,cy-18);
                Art.Dot(g,accent,cx+35,cy-18,2.4f);
            } else if(subject=="physics") {
                Art.Stroke(g,accent,2,cx-13,cy-16,cx-39,cy-16,cx-39,cy+15,cx+39,cy+15,cx+39,cy-16,cx+13,cy-16);
                Art.Round(g,R(cx-13,cy-21,26,10),2,SubjectBg(subject),accent);
                Art.Stroke(g,SubjectBg(subject),4,cx-5,cy+15,cx+5,cy+15);
                Art.Stroke(g,accent,2,cx-4,cy+6,cx-4,cy+24);
                Art.Stroke(g,accent,2,cx+4,cy+10,cx+4,cy+20);
            } else if(subject=="russian") {
                Art.Label(g,"[ … ], и [ … ].",thumb.X,thumb.Y,thumb.Width,thumb.Height,22,accent,true,StringAlignment.Center);
            } else {
                Art.Round(g,R(cx-26,cy-21,48,38),4,Art.White,accent);
                Art.Round(g,R(cx-16,cy-12,48,38),4,SubjectBg(subject),accent);
                Art.Stroke(g,accent,1.5f,cx-7,cy,cx+21,cy);
                Art.Stroke(g,accent,1.5f,cx-7,cy+9,cx+13,cy+9);
            }
            StudioTheme.Label(g,title,R(r.X+12,r.Y+75,r.Width-43,24),StudioTheme.Type.Label,Art.Ink);
            StudioTheme.Label(g,summary,R(r.X+12,r.Y+97,r.Width-24,22),StudioTheme.Type.Caption,Art.Muted);
            Art.Icon(g,"arrow",r.Right-28,r.Y+81,15,accent);
            Target(r,action,title);
        }
        void DrawRecents(Graphics g,float x,float width,bool home) {
            var files=VisibleFiles();
            StudioTheme.Label(g,home?"Недавние тетради":"Тетради по предмету",R(x,232,width,32),StudioTheme.Type.Section,Art.Ink);
            if(files.Length==0) {
                var r=R(x,276,width,128);
                Art.Round(g,r,StudioTheme.CardRadius,Art.White,Art.Line);
                Art.Icon(g,"other",x+16,r.Y+14,20,Art.Purple);
                StudioTheme.Label(g,"Тетрадей пока нет",R(x+16,r.Y+41,width-32,24),StudioTheme.Type.Label,Art.Ink);
                Art.Paragraph(g,"Открытые и сохранённые тетради появятся здесь.",x+16,r.Y+72,width-32,48,13,Art.Muted);
                return;
            }
            int count=VisibleFileCount();
            fileOffset=Math.Max(0,Math.Min(fileOffset,Math.Max(0,files.Length-count)));
            int shown=Math.Min(count,files.Length-fileOffset);
            Art.Round(g,R(x,276,width,shown*FileRow+32),StudioTheme.CardRadius,Art.White,Art.Line);
            for(int i=0;i<shown;i++) {
                var file=files[i+fileOffset];
                float y=FileStart+i*FileRow;
                var r=R(x+8,y,width-16,FileRow);
                string subject=page==ScreenPage.Files?librarySubject:file.Subjects.FirstOrDefault()??"other";
                if(Hover(r))Art.Round(g,r,StudioTheme.ControlRadius,Art.Sidebar);
                if(i<shown-1)Art.Stroke(g,Art.Line,1,x+16,r.Bottom,x+width-16,r.Bottom);
                Art.Round(g,R(x+16,y+12,32,32),StudioTheme.ControlRadius,SubjectBg(subject));
                Art.Icon(g,"other",x+24,y+20,16,SubjectFg(subject));
                StudioTheme.Label(g,Path.GetFileNameWithoutExtension(file.Path),R(x+58,y+7,width-76,23),StudioTheme.Type.Label,Art.Ink);
                string subtitle=Seed.Subject(subject);
                if(file.Opened.HasValue) subtitle+="  ·  "+file.Opened.Value.ToLocalTime().ToString("dd.MM.yyyy");
                StudioTheme.Label(g,subtitle,R(x+58,y+28,width-76,20),StudioTheme.Type.Caption,Art.Muted);
                Target(r,()=>OpenRecent(file),file.Path);
            }
            if(files.Length>shown) {
                StudioTheme.Label(g,(fileOffset+1)+"–"+(fileOffset+shown)+" из "+files.Length,
                    R(x+8,FileStart+shown*FileRow+20,width-16,24),StudioTheme.Type.Caption,Art.Muted);
            }
        }
        void DrawBoardControls(Graphics g) {
            float titleWidth=Math.Max(0,(screenW-ToolStripWidth())/2-80);
            if(titleWidth>95) {
                string subject=Seed.Subject(surface.Board.Subject);
                bool hasDistinctName=surface.Board.Name!=subject;
                Color paper=Art.ColorOf(surface.Board.Background,Art.White);
                bool dark=.2126*paper.R+.7152*paper.G+.0722*paper.B<128;
                StudioTheme.Label(g,surface.Board.Name,R(64,hasDistinctName?11:16,titleWidth,hasDistinctName?24:38),
                    StudioTheme.Type.Label,dark?Art.White:Art.Ink);
                if(hasDistinctName)StudioTheme.Label(g,subject,R(64,35,titleWidth,20),StudioTheme.Type.Caption,
                    dark?Art.C("#E0E0DC"):Art.Muted);
            }
            Button(g,R(14,16,38,38),"menu",null,()=>TogglePopup("main"),"Меню доски",active:popup=="main");
            float right=screenW-14;
            Button(g,R(right-38,16,38,38),"other",null,()=>TogglePopup("boards"),"Доски тетради",active:popup=="boards");
            if(screenW<1200) {
                Button(g,R(right-176,16,38,38),"spark",null,()=>TogglePopup("study"),"Учебные инструменты",active:popup=="study");
                Button(g,R(right-84,16,38,38),"save",null,()=>Save(false),"Сохранить · Ctrl+S",true);
                Button(g,R(right-130,16,38,38),"frame",null,()=>TogglePopup("lesson"),"Урок",active:popup=="lesson");
                return;
            }
            Button(g,R(right-314,16,38,38),"spark",null,()=>TogglePopup("study"),"Учебные инструменты",active:popup=="study");
            Button(g,R(right-170,16,92,38),null,"Сохранить",()=>Save(false),"Сохранить · Ctrl+S",true);
            Button(g,R(right-75,16,29,38),"external",null,Drive,"Сохранить в Google Диск · Ctrl+Shift+D");
            Button(g,R(right-268,16,94,38),"frame","Урок",()=>TogglePopup("lesson"),"Кадры, задания и таймер",active:popup=="lesson");
        }
        void DrawBoardMenu(Graphics g) {
            var r=R(14,68,300,512);
            PopupBase(g,r,surface.Board.Name);
            PopupRow(g,R(21,105,286,32),"back","К предметам",()=>Navigate(ScreenPage.Subjects));
            Art.Stroke(g,Art.Line,1,24,140,304,140);
            PopupRow(g,R(21,147,286,34),"open","Открыть тетрадь",OpenNotebook);
            PopupRow(g,R(21,181,286,34),"plus","Новая тетрадь",NewNotebook);
            PopupRow(g,R(21,215,286,34),"save","Сохранить как…",()=>Save(true));
            PopupRow(g,R(21,249,286,34),"external","Сохранить в Google Диск · Ctrl+Shift+D",Drive);
            PopupRow(g,R(21,283,286,34),"help","Справка и горячие клавиши",Help);
            Art.Stroke(g,Art.Line,1,24,324,304,324);
            PopupRow(g,R(21,330,286,34),"settings","Фон и разметка",()=>TogglePopup("background"));
            PopupRow(g,R(21,367,286,33),"pen","Графический планшет",ConfigureTablet);
            PopupRow(g,R(21,401,286,33),"settings","Настройки Google Диска",()=>ConfigureDrive(false));
            PopupRow(g,R(21,435,286,33),"link","Сайты доски",SavedSites);
            Palette(g,14,485,"Цвет холста",new[]{"#FFFFFF","#F8F9FB","#FFF8E7","#EDF7F3","#EBF3FB","#F3ECFA"},
                surface.Board.Background??"#FFFFFF",chosen=>{surface.Board.Background=chosen;MarkSettings();});
            Art.Label(g,dirty?"Есть изменения":path==null?"Локальная доска":"Тетрадь сохранена",26,541,272,28,12,Art.Muted);
        }
    }
}
