using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Polya {
    sealed partial class Workspace : Form {
        readonly Surface surface=new Surface();
        Bitmap frame;
        bool browserLayoutQueued;
        protected override CreateParams CreateParams {
            get {
                var parameters=base.CreateParams;
                parameters.Style|=0x02000000; // WS_CLIPCHILDREN
                return parameters;
            }
        }
        readonly List<HitTarget> hits=new List<HitTarget>();
        readonly ToolTip tips=new ToolTip{InitialDelay=600,ReshowDelay=150};
        readonly Timer recoveryTimer=new Timer{Interval=1800};
        readonly Timer zoomTimer=new Timer{Interval=15};
        readonly Timer renderTimer=new Timer{Interval=15};
        float targetZoom;
        PointF zoomAnchor;
        long zoomFrame;
        static readonly string ProfileRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Margins Studio");
        static readonly string RecoveryPath=Path.Combine(ProfileRoot,"session.polya");
        Notebook doc;
        string path,status="Готово к работе";
        bool dirty,firstLayout=true,recoveryAllowed;
        Task recovery;
        int version;
        float scale=1,screenW,screenH;
        PointF pointer=new PointF(-1,-1);
        bool pointerSeen;
        string lastTip;
        readonly string[] swatches={"#292826","#168542","#C93138","#236DB3","#C7700A","#5F43CD"};
        sealed class HitTarget { public RectangleF Rect; public Action Action; public string Tip; }
        public Workspace(string openPath=null,bool allowRecovery=true) {
            recoveryAllowed=allowRecovery;
            Text="Margins Studio";
            Font=new Font("Segoe UI",10);
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition=FormStartPosition.CenterScreen;
            var work=Screen.PrimaryScreen.WorkingArea;
            using(var display=CreateGraphics()) scale=Math.Max(1,display.DpiX/96f);
            MinimumSize=new Size(Math.Min((int)(965*scale),work.Width),Math.Min((int)(675*scale),work.Height));
            ClientSize=new Size(Math.Min((int)(1440*scale),work.Width-36),Math.Min((int)(865*scale),work.Height-65));
            KeyPreview=true; ResizeRedraw=true;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.Opaque,true);
            doc=Seed.Create(true);
            if(recoveryAllowed&&String.IsNullOrEmpty(openPath)&&File.Exists(RecoveryPath)) {
                try { doc=Notebook.Read(RecoveryPath); status="Локальная копия восстановлена"; firstLayout=false; }
                catch(Exception) { status="Не удалось восстановить локальную копию"; }
            }
            surface.Bind(doc.Boards[doc.Active]);
            surface.UseRaster();
            surface.Changed+=()=>{
                dirty=true;RecordSession();
                if(surface.Inking) {
                    Dirty(surface.StrokeDamage);
                    Dirty(R(194,screenH-56,88,40));
                } else Invalidate();
            };
            surface.EditMark+=EditMark;
            surface.PreviewLink+=Preview;
            surface.RevealTask+=ToggleTask;
            recoveryTimer.Tick+=AutoSave;
            zoomTimer.Tick+=(s,e)=>{
                float zoom=surface.Board.Zoom;
                double log=Math.Log(targetZoom/zoom);
                long now=Stopwatch.GetTimestamp();
                double elapsed=Math.Max(.012,Math.Min(.09,(now-zoomFrame)/(double)Stopwatch.Frequency));
                zoomFrame=now;
                if(Math.Abs(log)<.004) {surface.ZoomAt(targetZoom/zoom,zoomAnchor);StopZoom();RecordSession();}
                else surface.ZoomAt((float)Math.Exp(log*(1-Math.Exp(-elapsed/.045))),zoomAnchor);
                Dirty(surface.Area);
            };
            renderTimer.Tick+=(s,e)=>{
                if(page!=ScreenPage.Board||surface.Dragging) {renderTimer.Stop();return;}
                var completed=surface.PrepareTiles(5);
                var affected=RectangleF.Intersect(surface.Area,completed);
                if(affected.Width>0&&affected.Height>0)Dirty(affected);
                if(!surface.MoreTiles) renderTimer.Stop();
            };
            InitializeLesson();
            LoadRecent();
            LoadTabletSettings();
            LoadDriveOptions();
            AllowDrop=true;
            if(!String.IsNullOrEmpty(openPath)) LoadNotebook(openPath);
        }
        void AutoSave(object sender,EventArgs e) {
            if(recovery!=null&&!recovery.IsCompleted) return;
            recoveryTimer.Stop();
            var snapshot=Snapshot();
            int writing=version;
            if(driveOptions.Automatic)SendToDrive(snapshot,false);
            recovery=Task.Run(()=>{
                try { WriteRecovery(snapshot,RecoveryPath); }
                catch(Exception) {
                    if(!IsDisposed&&IsHandleCreated) try { BeginInvoke(new Action(()=>{ if(writing==version) Notice("Не удалось сохранить локальную копию"); })); }
                    catch(InvalidOperationException) {}
                }
            });
        }
        List<Mark> SnapshotMarks(Board board) {
            var marks=new List<Mark>(board.Marks);
            if(board!=surface.Board||textInput==null||textMark==null)return marks;
            if(String.IsNullOrWhiteSpace(textInput.Text)&&String.IsNullOrWhiteSpace(textMark.Title)) {
                marks.Remove(textMark);return marks;
            }
            var copy=textMark.Copy();copy.Text=textInput.Text;copy.Format=editingFormat.Copy();TextLayout.Fit(copy);
            int index=marks.IndexOf(textMark);
            if(index>=0)marks[index]=copy;else marks.Add(copy);
            return marks;
        }
        Notebook Snapshot() {
            return new Notebook {Id=doc.GetId(),Version=doc.Version,Active=doc.Active,Boards=doc.Boards.Select(b=>new Board {
                Name=b.Name,Subject=b.Subject,Zoom=presenting&&b==surface.Board?beforeZoom:b.Zoom,
                ViewX=presenting&&b==surface.Board?beforeX:b.ViewX,ViewY=presenting&&b==surface.Board?beforeY:b.ViewY,
                Background=b.Background,Pattern=b.Pattern,Straighten=b.Straighten,Marks=SnapshotMarks(b)
            }).ToList()};
        }
        void RecordSession() {
            if(!recoveryAllowed) return;
            version++;
            recoveryTimer.Stop(); recoveryTimer.Start();
        }
        protected override void OnFormClosing(FormClosingEventArgs e) {
            FinishText(true);
            if(presenting)EndPresentation();
            if(!CheckUnsaved()) {e.Cancel=true;return;}
            if(recoveryAllowed&&recoveryTimer.Enabled) {
                recoveryTimer.Stop();
                try {
                    if(recovery!=null) recovery.Wait();
                    var finalSnapshot=Snapshot();
                    WriteRecovery(finalSnapshot,RecoveryPath);
                    if(driveOptions.Automatic)SendToDrive(finalSnapshot,false);
                } catch(Exception ex) {
                    var choice=Prompts.Confirm(this,"Локальная копия недоступна","Не удалось сохранить локальную копию.\n"+ex.Message+"\n\nЗакрыть программу?","Закрыть");
                    if(choice!=DialogResult.Yes) {e.Cancel=true;RecordSession();return;}
                }
            }
            if(!closeWhenDriveDone&&driveWriter!=null) {
                closeWhenDriveDone=true;e.Cancel=true;Notice("Завершаю запись в папку Google Диска…");return;
            }
            base.OnFormClosing(e);
        }
        protected override void Dispose(bool disposing) {
            if(disposing) { CloseCanvasPanel();CloseBrowser();surface.Cancel();surface.ReleaseRaster();if(frame!=null){frame.Dispose();frame=null;}recoveryTimer.Dispose();zoomTimer.Dispose();renderTimer.Dispose();lessonTimer.Dispose();tips.Dispose(); }
            base.Dispose(disposing);
        }
        RectangleF R(float x,float y,float w,float h) { return new RectangleF(x,y,w,h); }
        void LayoutUi(Graphics g) {
            scale=Math.Max(1,g.DpiX/96f);
            surface.DeviceScale=scale;
            bool resize=screenW!=ClientSize.Width/scale||screenH!=ClientSize.Height/scale;
            screenW=ClientSize.Width/scale; screenH=ClientSize.Height/scale;
            surface.Area=R(0,0,Math.Max(1,screenW),Math.Max(1,screenH));
            if(presenting&&resize)FocusFrame(lessonFrames[lessonIndex]);
            if(firstLayout&&surface.Area.Width>100) {
                firstLayout=false;
                float initialZoom=Math.Min(1,Math.Min(surface.Area.Width/882f,surface.Area.Height/730f));
                foreach(var board in doc.Boards.Where(b=>b.Marks.Count>0)) {
                    board.Zoom=initialZoom;
                    board.ViewX=Math.Max(0,(surface.Area.Width-882*initialZoom)/2);
                    board.ViewY=32;
                }
            }
        }
        protected override void OnPaint(PaintEventArgs e) {
            var damaged=Rectangle.Intersect(e.ClipRectangle,ClientRectangle);
            if(damaged.Width<=0||damaged.Height<=0)return;
            if(frame==null||frame.Size!=ClientSize||frame.HorizontalResolution!=e.Graphics.DpiX||frame.VerticalResolution!=e.Graphics.DpiY) {
                if(frame!=null)frame.Dispose();
                frame=new Bitmap(ClientSize.Width,ClientSize.Height,PixelFormat.Format32bppRgb);
                frame.SetResolution(e.Graphics.DpiX,e.Graphics.DpiY);
                damaged=ClientRectangle;
            }
            LayoutUi(e.Graphics);
            QueueBrowserLayout();
            PositionTextBar();
            using(var g=Graphics.FromImage(frame)) {
                g.SetClip(damaged);
                Art.Fill(g,Art.White,damaged);
                g.ScaleTransform(scale,scale);
                Art.Prepare(g);
                DrawFrame(g);
            }
            var present=e.Graphics.Save();
            e.Graphics.InterpolationMode=InterpolationMode.NearestNeighbor;
            e.Graphics.PixelOffsetMode=PixelOffsetMode.Half;
            e.Graphics.DrawImage(frame,damaged,damaged,GraphicsUnit.Pixel);
            e.Graphics.Restore(present);
        }
        void QueueBrowserLayout() {
            if((browserHost==null&&canvasPanel==null)||browserLayoutQueued||!IsHandleCreated||IsDisposed)return;
            browserLayoutQueued=true;
            BeginInvoke(new Action(()=>{
                browserLayoutQueued=false;
                if(!IsDisposed)PositionCanvasPanel();
            }));
        }
        void DrawFrame(Graphics g) {
            hits.Clear();
            if(page!=ScreenPage.Board) { DrawLibrary(g); return; }
            if(presenting) {
                Art.Fill(g,Art.C("#F4F1FA"),surface.Area);
                var state=g.Save();
                g.SetClip(PresentationBounds(),System.Drawing.Drawing2D.CombineMode.Intersect);
                surface.Draw(g);g.Restore(state);
                DrawPresentation(g);
            } else {surface.Draw(g);DrawBoardShell(g);}
            if(surface.MoreTiles&&!surface.Dragging&&!renderTimer.Enabled)renderTimer.Start();
        }
        bool Hover(RectangleF rect) { return pointerSeen&&rect.Contains(pointer); }
        void Target(RectangleF rect,Action run,string tip=null) { hits.Add(new HitTarget{Rect=rect,Action=run,Tip=tip}); }
        void Button(Graphics g,RectangleF rect,string icon,string label,Action run,string tip=null,bool primary=false,bool active=false,bool disabled=false) {
            Color fg=primary?Art.White:active?Art.Purple:disabled?Art.Fade:Art.Ink;
            var fill=primary?(Hover(rect)?StudioTheme.ActionHover:Art.Purple):active?Art.Pale:Hover(rect)&&!disabled?Art.Sidebar:Art.White;
            Art.Round(g,rect,StudioTheme.ControlRadius,fill,primary||active?null:(Color?)Art.Line);
            if(label==null) Art.Icon(g,icon,rect.X+(rect.Width-19)/2,rect.Y+(rect.Height-19)/2,19,fg);
            else {
                float x=rect.X+(icon==null?6:12);
                if(icon!=null) { Art.Icon(g,icon,x,rect.Y+(rect.Height-18)/2,18,fg); x+=24; }
                Art.Label(g,label,x,rect.Y,rect.Right-x-(icon==null?6:7),rect.Height,13,fg,true,icon==null?StringAlignment.Center:StringAlignment.Near);
            }
            if(!disabled) Target(rect,run,tip);
        }
        static Color SubjectBg(string s) {
            switch(s) {case "math":return Art.Pale;case "physics":return Art.C("#DCF3EB");case "russian":return Art.C("#F9E6F0");default:return Art.C("#E6EDF5");}
        }
        static Color SubjectFg(string s) {
            switch(s) {case "math":return Art.Purple;case "physics":return Art.C("#217B64");case "russian":return Art.C("#A14871");default:return Art.C("#3D5F7D");}
        }
        void BottomButton(Graphics g,RectangleF r,string icon,string text,Action action,string tip) {
            if(Hover(r)) Art.Round(g,r,6,Art.Sidebar);
            if(icon!=null) Art.Icon(g,icon,r.X+(r.Width-17)/2,r.Y+7,17,Art.Muted);
            else Art.Label(g,text,r.X,r.Y,r.Width,r.Height,12,Art.Ink,true,StringAlignment.Center);
            Target(r,action,tip);
        }
        void Notice(string value) { status=value; Invalidate(); }
        void ViewChanged() { RecordSession(); Invalidate(); }
        void Zoom(float amount) {
            var area=surface.Area; AnimateZoom(amount,new PointF(area.Left+area.Width/2,area.Top+area.Height/2));
        }
        void AnimateZoom(float amount,PointF anchor) {
            targetZoom=Math.Max(.15f,Math.Min(4,(zoomTimer.Enabled?targetZoom:surface.Board.Zoom)*amount));
            zoomAnchor=anchor;
            if(!zoomTimer.Enabled)zoomFrame=Stopwatch.GetTimestamp();
            surface.AnimatingZoom=true;zoomTimer.Start();
        }
        void StopZoom() {zoomTimer.Stop();surface.AnimatingZoom=false;}
        string previousTool="select";
        readonly HashSet<Keys> heldToolKeys=new HashSet<Keys>();
        void ToolFromKey(KeyEventArgs e,string tool) {
            if(heldToolKeys.Add(e.KeyCode))ChooseTool(tool,true);
        }
        void ChooseTool(string tool,bool toggle=false) {
            if(tool=="undo"||tool=="redo") surface.Undo(tool=="redo");
            else {
                popup=null;
                if(surface.Dragging) {surface.Cancel();Capture=false;}
                if(toggle&&tool==surface.Tool&&previousTool!=tool)tool=previousTool;
                if(tool!=surface.Tool) {
                    previousTool=surface.Tool;surface.Tool=tool;
                    if(tool!="select")surface.ClearSelection();
                }
            }
            UpdateCursor();Invalidate();
        }
        void ToggleTidy() {surface.Tidy=!surface.Tidy; MarkSettings();}
        void Dirty(RectangleF rect) {
            Invalidate(Rectangle.FromLTRB((int)Math.Floor(rect.Left*scale),(int)Math.Floor(rect.Top*scale),
                (int)Math.Ceiling(rect.Right*scale),(int)Math.Ceiling(rect.Bottom*scale)));
        }
        PointF Logical(Point p) { return new PointF(p.X/scale,p.Y/scale); }
        Point Pixel(PointF p) { return new Point((int)(p.X*scale),(int)(p.Y*scale)); }
        HitTarget At(PointF p) { for(int i=hits.Count-1;i>=0;i--) if(hits[i].Rect.Contains(p)) return hits[i]; return null; }
        void UpdateCursor() {
            var hit=At(pointer);
            bool onBoard=page==ScreenPage.Board&&!presenting&&surface.Area.Contains(pointer);
            if(hit!=null||onBoard&&(surface.Space||surface.Tool=="hand")) {Cursor=Cursors.Hand;return;}
            if(onBoard&&surface.Tool=="select"&&DiagramEdit.HandleAt(surface.Selected,surface.World(pointer),9/surface.Board.Zoom)>=0) {
                Cursor=Cursors.SizeAll;return;
            }
            Cursor=onBoard&&surface.Tool!="select"&&!Surface.IsEraser(surface.Tool)?Cursors.Cross:Cursors.Default;
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(penId!=0)return;
            FinishText(true);
            Focus();
            var at=Logical(e.Location);pointer=at;pointerSeen=true;var control=At(at);
            if(e.Button==MouseButtons.Left&&control!=null&&e.Clicks==1) {control.Action();Invalidate();return;}
            if(page!=ScreenPage.Board) return;
            if(presenting) return;
            StopZoom();
            if(popup!=null) {popup=null; Invalidate(); return;}
            if(!surface.Area.Contains(at)||control!=null&&e.Button==MouseButtons.Left) return;
            if(e.Button==MouseButtons.Right) {CanvasMenu(e.Location);return;}
            if(e.Button==MouseButtons.Left&&e.Clicks>1&&surface.Tool=="select") surface.OnDouble(at);
            else if(e.Button==MouseButtons.Left||e.Button==MouseButtons.Middle) {
                surface.OnDown(at,e.Button==MouseButtons.Middle,(ModifierKeys&Keys.Shift)!=0);
                if(surface.Dragging) Capture=true;
            }
            if(surface.Inking)Dirty(R(at.X-16,at.Y-16,32,32));else Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if(penId!=0)return;
            var previous=pointer; var old=At(previous);
            pointer=Logical(e.Location); pointerSeen=true; var target=At(pointer);
            if(opacityApply!=null) {SetOpacityPointer(pointer.X);return;}
            if(surface.Dragging) {
                var changed=surface.Track(pointer,(ModifierKeys&Keys.Shift)!=0);
                if(!changed.IsEmpty)Dirty(changed);
            }
            if(lastTip!=(target==null?null:target.Tip)) {lastTip=target==null?null:target.Tip; tips.SetToolTip(this,lastTip??"");}
            UpdateCursor();
            if(old!=target) {
                if(old!=null) Dirty(RectangleF.Inflate(old.Rect,2,2));
                if(target!=null) Dirty(RectangleF.Inflate(target.Rect,2,2));
            }
            if(page==ScreenPage.Board&&Surface.IsEraser(surface.Tool)) {
                Dirty(R(previous.X-12,previous.Y-12,24,24));
                Dirty(R(pointer.X-12,pointer.Y-12,24,24));
            }
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if(penId!=0)return;
            if(opacityApply!=null) {
                SetOpacityPointer(Logical(e.Location).X);
                var apply=opacityApply;opacityApply=null;
                Capture=false;apply(opacityPreview);Invalidate();return;
            }
            if(surface.Dragging) {
                bool inking=surface.Inking;
                surface.OnUp(Logical(e.Location),(ModifierKeys&Keys.Shift)!=0);
                Capture=false;UpdateCursor();if(!inking)ViewChanged();
            }
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if(!Capture&&opacityApply!=null){opacityApply=null;Invalidate();}
            if(penId==0&&!Capture&&surface.Dragging) {surface.Cancel(); Invalidate();}
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); pointerSeen=false; Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) {
            base.OnMouseWheel(e);
            var at=Logical(e.Location);
            if(page!=ScreenPage.Board) {ScrollLibrary(e.Delta);return;}
            if(presenting||surface.Dragging||!surface.Area.Contains(at)) return;
            AnimateZoom((float)Math.Pow(1.13,e.Delta/120.0),at);
        }
        protected override void OnKeyDown(KeyEventArgs e) {
            base.OnKeyDown(e);
            if(e.KeyCode==Keys.Escape&&browserHost!=null&&canvasPanel==null&&popup==null) {
                CloseBrowser();e.SuppressKeyPress=true;return;
            }
            if(textInput!=null&&e.Control&&e.KeyCode==Keys.S){Save(e.Shift);e.SuppressKeyPress=true;return;}
            if(textInput!=null&&(textInput.Focused||textBar!=null&&textBar.ContainsFocus)||canvasPanel!=null&&canvasPanel.ContainsFocus)return;
            if(presenting) {
                if(e.KeyCode==Keys.Escape) EndPresentation();
                else if(e.KeyCode==Keys.Right||e.KeyCode==Keys.Space||e.KeyCode==Keys.PageDown) StepLesson(1);
                else if(e.KeyCode==Keys.Left||e.KeyCode==Keys.PageUp) StepLesson(-1);
                else if(e.KeyCode==Keys.Enter) RevealOnSlide();
                e.SuppressKeyPress=true;return;
            }
            if(page!=ScreenPage.Board) {
                if(e.Control&&e.KeyCode==Keys.O) OpenNotebook();
                else if(e.KeyCode==Keys.Escape&&page==ScreenPage.Files) Navigate(ScreenPage.Subjects);
                return;
            }
            if(HandleTabletKey(e))return;
            if(e.KeyCode==Keys.Escape&&popup!=null) {popup=null;Invalidate();return;}
            if(e.Control) {
                switch(e.KeyCode) {
                    case Keys.Z: surface.Undo(e.Shift); break;
                    case Keys.Y: surface.Undo(true); break;
                    case Keys.S: Save(e.Shift); break;
                    case Keys.O: OpenNotebook(); break;
                    case Keys.N: NewNotebook(); break;
                    case Keys.D:
                        if(e.Shift)Drive();else DuplicateSelected();break;
                    case Keys.V: if(!PasteBoardContent())return;break;
                    default:return;
                }
            } else switch(e.KeyCode>=Keys.NumPad0&&e.KeyCode<=Keys.NumPad9?(Keys)((int)Keys.D0+(int)e.KeyCode-(int)Keys.NumPad0):e.KeyCode) {
                case Keys.Space: surface.Space=true; UpdateCursor(); break;
                case Keys.Delete: if(!surface.Dragging) surface.Delete();break;
                case Keys.Escape: surface.Cancel(); surface.ClearSelection(); Capture=false; ToolFromKey(e,"select"); break;
                case Keys.V: ToolFromKey(e,"select");break; case Keys.H:ToolFromKey(e,"hand");break; case Keys.P:ToolFromKey(e,"pen");break;
                case Keys.R: ToolFromKey(e,"rect");break; case Keys.O:ToolFromKey(e,"ellipse");break; case Keys.A:ToolFromKey(e,"arrow");break;
                case Keys.I: case Keys.L: ToolFromKey(e,"line");break; case Keys.T:ToolFromKey(e,"text");break; case Keys.N:ToolFromKey(e,"note");break;
                case Keys.D: ToolFromKey(e,"diamond");break;
                case Keys.K: ToolFromKey(e,"link");break; case Keys.E:ToolFromKey(e,e.Shift?"pixel":"eraser");break;
                case Keys.Q: surface.KeepTool=!surface.KeepTool;break;
                case Keys.D1: ToolFromKey(e,"select");break;
                case Keys.D2: ToolFromKey(e,"rect");break;
                case Keys.D3: ToolFromKey(e,"diamond");break;
                case Keys.D4: ToolFromKey(e,"ellipse");break;
                case Keys.D5: ToolFromKey(e,"arrow");break;
                case Keys.D6: ToolFromKey(e,"line");break;
                case Keys.D7: ToolFromKey(e,"pen");break;
                case Keys.D8: ToolFromKey(e,"text");break;
                case Keys.D9: if(e.Shift)AddWorksheet();else ToolFromKey(e,"note");break;
                case Keys.F: AddFrame();break;
                case Keys.G: ToolFromKey(e,"laser");break;
                case Keys.X: if(!e.Shift)return;ToggleTidy();break;
                case Keys.F1: Help();break; case Keys.F2: RenameBoard();break; case Keys.D0:surface.Fit();ViewChanged();break;
                case Keys.F5: StartPresentation();break;
                case Keys.Enter:
                    if(surface.Selected!=null) {
                        if(surface.Selected.Kind=="link") Preview(surface.Selected);
                        else if(surface.Selected.Kind=="task") ToggleTask(surface.Selected);
                        else EditMark(surface.Selected);
                    }
                    break;
                default:return;
            }
            e.SuppressKeyPress=true; Invalidate();
        }
        protected override void OnKeyUp(KeyEventArgs e) {base.OnKeyUp(e);heldToolKeys.Remove(e.KeyCode);if(e.KeyCode==Keys.Space) {surface.Space=false; UpdateCursor();}}
        protected override void OnDeactivate(EventArgs e) {base.OnDeactivate(e);heldToolKeys.Clear();surface.Space=false;EndPen();}
        void SelectBoard(int index) {
            CloseCanvasPanel();CloseBrowser();
            if(index==doc.Active) return;
            StopZoom();
            doc.Active=index; surface.Bind(doc.Boards[index]); ChooseTool("select"); ViewChanged();
        }
        void AddBoard() {
            string[] subjects=Seed.Subjects.Select(Seed.Subject).ToArray();
            string name; int subject;
            if(!Dialogs.BoardName(this,"Новая доска","",subjects,out name,out subject)) return;
            doc.Boards.Add(Board.Make(name,Seed.Subjects[subject]));
            SelectBoard(doc.Boards.Count-1);
            dirty=true; Invalidate();
        }
        void RenameBoard() {
            string name; int unused;
            if(Dialogs.BoardName(this,"Название доски",surface.Board.Name,null,out name,out unused)) {
                surface.Board.Name=name; dirty=true; ViewChanged();
            }
        }
        void DeleteBoard() {
            if(doc.Boards.Count<2) {Prompts.Alert(this,"Последняя доска","В тетради должна остаться хотя бы одна доска.");return;}
            if(Prompts.Confirm(this,"Удалить доску?","Доска «"+surface.Board.Name+"» и её объекты будут удалены из тетради.","Удалить")!=DialogResult.Yes) return;
            surface.Forget(surface.Board); doc.Boards.RemoveAt(doc.Active);
            doc.Active=Math.Max(0,doc.Active-1); surface.Bind(doc.Boards[doc.Active]);
            dirty=true; ViewChanged();
        }
        void EditMark(Mark mark) {
            if(mark==null) return;
            var board=surface.Board;
            bool existing=board.Marks.Contains(mark);
            Action<Mark> done=next=>{
                if(surface.Board!=board||existing&&!board.Marks.Contains(mark))return;
                CommitEditedMark(mark,next);
            };
            switch(mark.Kind) {
                case "attachment":if(BoardMedia.IsVideo(mark))OpenWebPage(mark);else SaveAttachment(mark);return;
                case "diagram":DiagramEdit.Properties(this,mark,done);return;
                case "task":EditTask(mark,done);return;
                case "frame":
                    string name;int unused;
                    if(!Dialogs.BoardName(this,"Название кадра",mark.Title,null,out name,out unused))return;
                    var frame=mark.Copy();frame.Title=name;done(frame);return;
                case "graph":Dialogs.Graph(this,mark,done);return;
                case "trig":Dialogs.Trig(this,mark,done);return;
                case "text":EditTextOnCanvas(mark);return;
                case "heading":case "note":case "link":Dialogs.Edit(this,mark,done);return;
                default:return;
            }
        }
        void CommitEditedMark(Mark mark,Mark next) {
            if(next==null) return;
            bool added=!surface.Board.Marks.Contains(mark);
            if(next.Kind=="text"||next.Kind=="note") TextLayout.Fit(next);
            if(added&&next.Kind=="link") {ChooseTool("select");OpenBoardAddress(new Uri(next.Text),new PointF(mark.X,mark.Y));return;}
            if(added) {surface.Add(next);if(!surface.KeepTool||mark.Kind=="graph"||mark.Kind=="trig") surface.Tool="select";}
            else surface.Replace(mark,next);
            Invalidate();
        }
        void NewWidget(string kind) {
            var center=surface.Center();
            var graph=kind=="graph";
            var widget=Mark.Make(kind,center.X-215,center.Y-155,430,graph?310:346,graph?"График функции":"Тригонометрическая окружность",graph?"sin(x)":"");
            surface.Add(widget);ChooseTool("select");
            if(graph) EditMark(widget);
        }
        void Calculator() { new CalculatorWindow().OnBoard(this,result=>{}); }
        void Reference() {
            Dialogs.Reference(this,surface.Board.Subject,InsertReference);
        }
        void InsertReference(string[] reference) {
            if(reference==null) return;
            var center=surface.Center();
            var m=Mark.Make("text",center.X-220,center.Y-85,440,150,reference[0],reference[1]); TextLayout.Fit(m); surface.Add(m); ChooseTool("select");
        }
        void OpenPageEntry() {
            var point=surface.Center();
            EditMark(Mark.Make("link",point.X,point.Y,285,94));
        }
        bool PasteBoardContent() {
            try {
                if(Clipboard.ContainsImage()) {
                    using(var image=Clipboard.GetImage())
                    using(var copy=new MemoryStream()) {
                        image.Save(copy,ImageFormat.Png);copy.Position=0;
                        surface.Add(LessonArt.Worksheet(copy,surface.Center(),"Изображение"));
                    }
                    ChooseTool("select");return true;
                }
                if(Clipboard.ContainsFileDropList()) {
                    InsertBoardFiles(Clipboard.GetFileDropList().Cast<string>(),surface.Board,surface.Center());
                    return true;
                }
                Uri address;
                if(Clipboard.ContainsText()&&Dialogs.Url(Clipboard.GetText().Trim(),out address)) {
                    OpenBoardAddress(address,surface.Center());return true;
                }
            } catch(Exception ex) {Notice("Не удалось вставить содержимое буфера. "+ex.Message);}
            return false;
        }
        void SavedSites() {
            var sites=surface.Board.Marks.Where(m=>m.Kind=="link").ToArray();
            var sheet=new Sheet("Сайты доски","Выберите сайт, чтобы открыть его в браузере",400,360);
            var list=sheet.Put(new ListBox{DisplayMember="Text",HorizontalScrollbar=true},22,96,356,196);
            list.Items.AddRange(sites);
            if(sites.Length>0)list.SelectedIndex=0;
            else sheet.Caption("На этой доске пока нет закреплённых сайтов.",24,96,350);
            sheet.Footer("Открыть",()=>list.SelectedItem is Mark);
            list.DoubleClick+=(s,e)=>{if(list.SelectedItem is Mark)sheet.AcceptButton.PerformClick();};
            sheet.OnBoard(this,result=>{if(result==DialogResult.OK)Preview((Mark)list.SelectedItem);});
        }
        void Preview(Mark mark) {
            if(mark.Kind=="text"&&mark.Format!=null&&!String.IsNullOrEmpty(mark.Format.Link)) {
                var link=mark.Copy();link.Kind="link";link.Text=mark.Format.Link;link.Format=null;
                OpenWebPage(link);
            } else OpenWebPage(mark);
        }
        void Help() { Dialogs.Help(this); }
        void CanvasMenu(Point at) {
            contextAt=Logical(at);popup="canvas";Invalidate();
        }
        bool CheckUnsaved() {
            if(!dirty) return true;
            var choice=Prompts.Changes(this);
            return choice==DialogResult.No||choice==DialogResult.Yes&&Save(false);
        }
        bool Save(bool copy) {
            FinishText(true);
            string candidate=path;
            if(copy||String.IsNullOrEmpty(candidate)) {
                candidate=FileSheet.Pick(this,true,path==null?null:Path.GetDirectoryName(path),path==null?"Моя тетрадь.polya":Path.GetFileName(path));
                if(candidate==null) return false;
            }
            string previousId=doc.Id;
            if(copy&&path!=null&&!String.Equals(candidate,path,StringComparison.OrdinalIgnoreCase))doc.Id=null;
            try {
                doc.Write(candidate);path=candidate;Remember(candidate);dirty=false;
                Notice("Сохранено: "+Path.GetFileName(path));
                if(driveOptions.Automatic)SendToDrive(Snapshot(),false);
                return true;
            }
            catch(Exception ex) {doc.Id=previousId;Prompts.Alert(this,"Не удалось сохранить файл",ex.Message);return false;}
        }
        void OpenNotebook() {
            string selected=FileSheet.Pick(this,false,path==null?null:Path.GetDirectoryName(path),null);
            if(selected!=null&&CheckUnsaved()) LoadNotebook(selected);
        }
        void LoadNotebook(string source) {
            try { var candidate=Notebook.Read(source);
                if(page==ScreenPage.Files) {int wanted=candidate.Boards.FindIndex(b=>b.Subject==librarySubject); if(wanted>=0&&candidate.Boards[candidate.Active].Subject!=librarySubject) candidate.Active=wanted;}
                SetNotebook(candidate,source); Remember(source); }
            catch(Exception ex) { Prompts.Alert(this,"Не удалось открыть файл",ex.Message); }
        }
        void NewNotebook() {if(CheckUnsaved()) SetNotebook(Seed.Create(false),null);}
        void SetNotebook(Notebook next,string source) {
            doc=next; path=source; dirty=false; firstLayout=false; Navigate(ScreenPage.Board);
            surface.Reset(); surface.Bind(doc.Boards[doc.Active]); ChooseTool("select"); RecordSession();
            Notice(source==null?"Новая тетрадь":"Открыт файл: "+Path.GetFileName(source));
        }
    }
}
