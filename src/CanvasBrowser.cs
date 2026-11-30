using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Polya {
    sealed partial class Workspace {
        Mark browserMark;
        Panel browserHost;
        bool resizingBrowser;
        Rectangle browserFloatingBounds;
        LiveWebInk browserInk;
        Point resizeOrigin;
        Rectangle resizeStart;
        BrowserChrome browserChrome;
        float browserFit=1;
        double browserFloatingZoom=1;
        bool browserWasPinned;
        float BrowserDisplayScale() {return BrowserContentScale()*browserFit;}

        // Use the physical window's dimensions and the page magnification together.
        // Dividing the two retains its viewport size in CSS pixels.
        bool BrowserAnchored {get{return browserMark!=null&&(browserMark.PinnedWeb||BoardMedia.IsVideo(browserMark));}}
        float BrowserContentScale() {
            if(!BrowserAnchored)return 1;
            if(BoardMedia.IsVideo(browserMark))return surface.Board.Zoom;
            float nominal=browserMark.BrowserWidth??Math.Max(370,Math.Min(760,browserMark.W));
            return Math.Max(.025f,surface.Board.Zoom*browserMark.W/nominal);
        }
        sealed class BrowserChrome : IDisposable {
            public readonly WebView2 View;
            readonly Panel holder;
            readonly FlowLayoutPanel header;
            readonly Dictionary<Control,int> widths=new Dictionary<Control,int>();
            readonly Font originalHandleFont;
            readonly Control handle;
            Font scaledHandleFont;
            float lastScale;
            double requestedZoom;
            bool? lastPinned;
            string desiredMetrics,appliedMetrics;
            bool updatingMetrics,disposed;
            public BrowserChrome(Panel holder,FlowLayoutPanel header,WebView2 web,Control handle) {
                this.holder=holder;this.header=header;View=web;this.handle=handle;
                originalHandleFont=handle.Font;
                foreach(Control control in header.Controls)widths.Add(control,control.Width);
            }
            public void Apply(float pixels,float deviceScale,double pageZoom,bool pinned) {
                if(lastScale!=pixels) {
                    lastScale=pixels;
                    holder.SuspendLayout();header.SuspendLayout();
                    header.Height=Math.Max(3,(int)Math.Round(55*pixels));
                    foreach(var entry in widths) {
                        var control=entry.Key;
                        control.Width=Math.Max(1,(int)Math.Round(entry.Value*pixels));
                        control.Height=Math.Max(1,(int)Math.Round(35*pixels));
                        control.Margin=new Padding(Math.Max(0,(int)Math.Round(3*pixels)));
                        var button=control as SheetButton;
                        if(button!=null){button.DrawingScale=pixels;button.Invalidate();}
                    }
                    var font=new Font(originalHandleFont.FontFamily,Math.Max(1,originalHandleFont.Size*pixels),originalHandleFont.Style);
                    handle.Font=font;
                    if(scaledHandleFont!=null)scaledHandleFont.Dispose();
                    scaledHandleFont=font;
                    int border=Math.Max(1,(int)Math.Round(7*pixels));
                    foreach(var grip in holder.Controls.OfType<Panel>().Where(panel=>panel!=header)) {
                        if(grip.Dock==DockStyle.Left||grip.Dock==DockStyle.Right)grip.Width=border;
                        if(grip.Dock==DockStyle.Top||grip.Dock==DockStyle.Bottom)grip.Height=border;
                    }
                    header.ResumeLayout();holder.ResumeLayout();
                }
                var web=View.CoreWebView2;
                if(web==null)return;
                if(lastPinned!=pinned) {
                    web.Settings.IsZoomControlEnabled=!pinned;
                    lastPinned=pinned;
                }
                double nativeZoom=Math.Max(.25,Math.Min(5,pageZoom));
                if(Math.Abs(requestedZoom-nativeZoom)>=.0001) {
                    if(pinned||requestedZoom>0)View.ZoomFactor=nativeZoom;
                    requestedZoom=nativeZoom;
                }

                // WebView2 clamps its native zoom. Outside that range, preserve the CSS viewport
                // and apply the remaining scale in the Chromium compositor.
                if(pinned&&Math.Abs(nativeZoom-pageZoom)>=.0001) {
                    double ratio=pageZoom/nativeZoom;
                    var width=Math.Max(1,Math.Min(100000,(int)Math.Round(View.ClientSize.Width/(deviceScale*ratio))));
                    var height=Math.Max(1,Math.Min(100000,(int)Math.Round(View.ClientSize.Height/(deviceScale*ratio))));
                    desiredMetrics=String.Format(CultureInfo.InvariantCulture,
                        "{{\"width\":{0},\"height\":{1},\"deviceScaleFactor\":{3:R},\"mobile\":false,\"scale\":{2:R}",
                        width,height,ratio,deviceScale)+"}";
                } else desiredMetrics=null;
                if(!updatingMetrics&&desiredMetrics!=appliedMetrics)UpdateMetrics(web);
            }
            async void UpdateMetrics(CoreWebView2 web) {
                updatingMetrics=true;
                string next=desiredMetrics;
                try {
                    if(next==null)await web.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride","{}");
                    else await web.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride",next);
                } catch(ArgumentException) {}
                catch(InvalidOperationException) {}
                catch(System.Runtime.InteropServices.COMException) {}
                if(disposed||holder.IsDisposed||!holder.IsHandleCreated)return;
                try {
                    holder.BeginInvoke(new Action(()=>{
                        if(disposed)return;
                        updatingMetrics=false;
                        appliedMetrics=next;
                        if(desiredMetrics!=appliedMetrics)UpdateMetrics(web);
                    }));
                } catch(InvalidOperationException) {}
            }
            public void Dispose() {
                disposed=true;
                if(scaledHandleFont!=null){scaledHandleFont.Dispose();scaledHandleFont=null;}
            }
        }

        Mark StoreBrowser(Mark mark,Action<Mark> change) {
            if(browserMark!=null)mark=browserMark;
            var next=mark.Copy();
            change(next);
            if(surface.Board.Marks.Contains(mark))surface.Replace(mark,next);
            else surface.Add(next);
            browserMark=next;surface.ActiveBrowserMark=next;
            return next;
        }
        RectangleF BrowserWorld(Rectangle bounds) {
            var origin=surface.World(Logical(bounds.Location));
            return new RectangleF(origin.X,origin.Y,bounds.Width/(scale*surface.Board.Zoom),bounds.Height/(scale*surface.Board.Zoom));
        }
        void PinBrowser(Mark mark,Rectangle bounds,Uri address) {
            var rect=BrowserWorld(bounds);
            float priorScale=BrowserContentScale();
            double pageZoom=browserMark!=null&&browserMark.PinnedWeb?(browserMark.BrowserPageZoom??1):browserFloatingZoom;
            StoreBrowser(mark,m=>{
                m.PinnedWeb=true;m.X=rect.X;m.Y=rect.Y;m.W=rect.Width;m.H=rect.Height;
                m.BrowserWidth=bounds.Width/(scale*priorScale);m.BrowserHeight=bounds.Height/(scale*priorScale);
                m.BrowserPageZoom=pageZoom;m.Text=address.AbsoluteUri;
            });
            Invalidate();
        }
        sealed class BrowserPanel : Panel {
            [StructLayout(LayoutKind.Sequential)]
            struct WindowPosition {
                public IntPtr Handle,InsertAfter;
                public int X,Y,Width,Height;
                public uint Flags;
            }
            protected override void WndProc(ref Message message) {
                if(message.Msg==0x46&&message.LParam!=IntPtr.Zero) { // WM_WINDOWPOSCHANGING
                    var position=(WindowPosition)Marshal.PtrToStructure(message.LParam,typeof(WindowPosition));
                    position.Flags|=0x100; // SWP_NOCOPYBITS
                    Marshal.StructureToPtr(position,message.LParam,false);
                }
                base.WndProc(ref message);
            }
        }
        Rectangle browserClip;
        Rectangle BrowserViewport() {
            int top=(int)Math.Ceiling(68*scale)+1;
            return Rectangle.FromLTRB(0,top,ClientSize.Width,Math.Max(top,ClientSize.Height));
        }
        void SetBrowserBounds(Panel holder,Rectangle bounds) {
            var previous=holder.Bounds;
            if(previous!=bounds)holder.Bounds=bounds;
            var clip=Rectangle.Intersect(bounds,BrowserViewport());
            clip.Offset(-bounds.X,-bounds.Y);
            bool clipped=clip!=new Rectangle(Point.Empty,bounds.Size);
            if(clipped&&(holder.Region==null||clip!=browserClip)||!clipped&&holder.Region!=null) {
                var old=holder.Region;
                var region=clipped?new Region(clip):null;
                if(region!=null&&(clip.Width<=0||clip.Height<=0))region.MakeEmpty();
                holder.Region=region;browserClip=clip;
                if(old!=null)old.Dispose();
                Invalidate(previous);
            }
            if(previous!=bounds) {
                Invalidate(previous);
                Invalidate(bounds);
                holder.Invalidate(true);
            }
        }
        Rectangle BrowserBounds() {
            var display=surface.ScreenRect(browserMark.Bounds);
            return new Rectangle((int)Math.Round(display.X*scale),(int)Math.Round(display.Y*scale),
                Math.Max(1,(int)Math.Round(display.Width*scale)),Math.Max(1,(int)Math.Round(display.Height*scale)));
        }
        internal void CopyBrowserTool(Surface target,bool inverted) {
            target.Tool=inverted?"eraser":Surface.IsEraser(surface.Tool)?surface.Tool:"pen";
            target.Color=surface.Color;target.Weight=surface.Weight;target.Opacity=surface.Opacity;
            target.Dash=surface.Dash;target.Fill=surface.Fill;target.Tidy=surface.Tidy;
        }
        internal float BrowserPressure(PenInfo sample) {
            return !tablet.Pressure||(sample.Mask&PressureMask)==0?1:.25f+.75f*Math.Min(1024,sample.Pressure)/1024f;
        }
        internal bool BrowserEraser(PenInfo sample) {return tablet.EraserEnd&&(sample.Flags&(Inverted|Eraser))!=0;}
        void AlignWebInk() {
            if(browserHost==null||browserInk==null||IsDisposed)return;
            var web=browserHost.Controls.OfType<WebView2>().FirstOrDefault();
            if(web==null||!web.Visible){browserInk.Hide();return;}
            var full=web.RectangleToScreen(web.ClientRectangle);
            var clip=Rectangle.Intersect(full,RectangleToScreen(BrowserViewport()));
            browserInk.Place(this,full,clip,scale*BrowserDisplayScale());
        }
        protected override void OnLocationChanged(EventArgs e) {base.OnLocationChanged(e);AlignWebInk();}
        protected override void OnVisibleChanged(EventArgs e) {base.OnVisibleChanged(e);AlignWebInk();}
        void AddBrowserMoveHandle(Control handle,Panel holder,Mark mark,WebView2 browser) {
            handle.MouseDown+=(s,e)=>{
                if(e.Button!=MouseButtons.Left||browserFit<1)return;
                resizingBrowser=true;resizeOrigin=handle.PointToScreen(e.Location);
                resizeStart=holder.Bounds;handle.Capture=true;
            };
            handle.MouseMove+=(s,e)=>{
                if(!resizingBrowser||!handle.Capture)return;
                var at=handle.PointToScreen(e.Location);
                var next=new Rectangle(resizeStart.X+at.X-resizeOrigin.X,
                    Math.Max(BrowserViewport().Top,resizeStart.Y+at.Y-resizeOrigin.Y),resizeStart.Width,resizeStart.Height);
                SetBrowserBounds(holder,next);
                browserFloatingBounds=holder.Bounds;
                AlignWebInk();
            };
            handle.MouseCaptureChanged+=(s,e)=>{
                if(!resizingBrowser||handle.Capture)return;
                resizingBrowser=false;
                if(browserMark!=null&&browserMark.PinnedWeb&&holder.Bounds!=resizeStart)
                    PinBrowser(mark,holder.Bounds,browser.Source??new Uri(browserMark.Text));
                Invalidate();
            };
            handle.MouseUp+=(s,e)=>handle.Capture=false;
        }
        void AddBrowserGrip(Panel holder,Mark mark,WebView2 browser) {
            foreach(var dock in new[]{DockStyle.Top,DockStyle.Bottom,DockStyle.Left,DockStyle.Right})
                AddBrowserResizeHandle(holder,mark,browser,dock);
        }
        void AddBrowserResizeHandle(Panel holder,Mark mark,WebView2 browser,DockStyle edge) {
            bool vertical=edge==DockStyle.Top||edge==DockStyle.Bottom;
            var grip=new Panel{Dock=edge,Width=7,Height=7,Cursor=vertical?Cursors.SizeNS:Cursors.SizeWE,BackColor=Art.Line};
            grip.MouseDown+=(s,e)=>{
                if(e.Button!=MouseButtons.Left||browserFit<1)return;
                resizingBrowser=true;resizeOrigin=grip.PointToScreen(e.Location);resizeStart=holder.Bounds;grip.Capture=true;
            };
            grip.MouseMove+=(s,e)=>{
                if(!resizingBrowser)return;
                var current=grip.PointToScreen(e.Location);
                var dx=current.X-resizeOrigin.X;var dy=current.Y-resizeOrigin.Y;
                int left=resizeStart.Left,right=resizeStart.Right,top=resizeStart.Top,bottom=resizeStart.Bottom;
                int minW=Math.Max(24,(int)(320*scale*BrowserContentScale())),minH=Math.Max(24,(int)(170*scale*BrowserContentScale()));
                switch(edge) {
                    case DockStyle.Left:left=Math.Min(right-minW,Math.Max(0,left+dx));break;
                    case DockStyle.Right:right=Math.Max(left+minW,Math.Min(ClientSize.Width,right+dx));break;
                    case DockStyle.Top:top=Math.Min(bottom-minH,Math.Max(BrowserViewport().Top,top+dy));break;
                    case DockStyle.Bottom:bottom=Math.Max(top+minH,Math.Min(ClientSize.Height,bottom+dy));break;
                }
                SetBrowserBounds(holder,Rectangle.FromLTRB(left,top,right,bottom));
                browserFloatingBounds=holder.Bounds;
                AlignWebInk();
            };
            grip.MouseCaptureChanged+=(s,e)=>{
                if(!resizingBrowser||grip.Capture)return;
                resizingBrowser=false;
                if(browserMark!=null&&browserMark.PinnedWeb)
                    PinBrowser(mark,holder.Bounds,browser.Source??new Uri(browserMark.Text));
                Invalidate();
            };
            grip.MouseUp+=(s,e)=>grip.Capture=false;
            holder.Controls.Add(grip);grip.BringToFront();
        }

        protected override void OnDragEnter(DragEventArgs e) { OnDragOver(e); }
        protected override void OnDragOver(DragEventArgs e) {
            if(page!=ScreenPage.Board||presenting||e.Data==null)return;
            if((e.AllowedEffect&DragDropEffects.Copy)!=0&&(e.Data.GetDataPresent(DataFormats.FileDrop)||e.Data.GetDataPresent(DataFormats.UnicodeText)||e.Data.GetDataPresent("UniformResourceLocatorW")))
                e.Effect=DragDropEffects.Copy;
        }
        protected override void OnDragDrop(DragEventArgs e) {
            if(page!=ScreenPage.Board||presenting||e.Data==null)return;
            var board=surface.Board;
            var center=surface.World(Logical(PointToClient(new Point(e.X,e.Y))));
            var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(paths!=null) {
                InsertBoardFiles(paths,board,center);
                return;
            }
            var value=e.Data.GetData(DataFormats.UnicodeText) as string;
            if(String.IsNullOrWhiteSpace(value)) {
                var url=e.Data.GetData("UniformResourceLocatorW") as MemoryStream;
                if(url!=null)value=System.Text.Encoding.Unicode.GetString(url.ToArray()).TrimEnd('\0');
            }
            Uri uri;
            if(value!=null&&Dialogs.Url(value.Trim(),out uri))OpenBoardAddress(uri,center);
        }
        async void InsertBoardFiles(IEnumerable<string> paths,Board board,PointF center) {
            var files=paths.Take(12).ToArray();
            foreach(var file in files) {
                if(IsDisposed||page!=ScreenPage.Board||surface.Board!=board)return;
                await AttachToBoard(file,board,center,files.Length==1);
                center=new PointF(center.X+26,center.Y+26);
            }
        }
        async void OpenBoardAddress(Uri address,PointF center) {
            var board=surface.Board;
            if(BoardMedia.IsImage(address.AbsolutePath)||BoardMedia.VideoType(address.AbsolutePath)!=null) {
                try {
                    var media=await BoardMedia.Download(address,center);
                    if(media!=null){OnMediaReady(board,()=>InsertMediaMark(media,true));return;}
                } catch(Exception ex) {
                    OnMediaReady(board,()=>Notice("Не удалось вставить медиа. "+ex.Message));
                    return;
                }
            }
            OnMediaReady(board,()=>{
                ChooseTool("select");
                OpenWebPage(Mark.Make("link",center.X,center.Y,285,94,address.Host,address.AbsoluteUri));
            });
        }
        async Task AttachToBoard(string file,Board board,PointF center,bool previewVideo=true) {
            try {
                var mark=await Task.Run(()=>{
                    var info=new FileInfo(file);
                    if(BoardMedia.IsImage(info.Name))return LessonArt.Worksheet(info.FullName,center);
                    if(!info.Exists||info.Length>BoardMedia.FileLimit)throw new IOException("Поддерживаются файлы до 16 МБ.");
                    using(var input=info.Open(FileMode.Open,FileAccess.Read,FileShare.Read)) {
                        if(input.Length>BoardMedia.FileLimit)throw new IOException("Поддерживаются файлы до 16 МБ.");
                        var bytes=new byte[(int)input.Length];
                        int got=0;
                        while(got<bytes.Length) {
                            int read=input.Read(bytes,got,bytes.Length-got);
                            if(read==0)throw new IOException("Файл изменился при чтении.");
                            got+=read;
                        }
                        return BoardMedia.Attachment(info.Name,center,bytes);
                    }
                });
                OnMediaReady(board,()=>InsertMediaMark(mark,previewVideo));
            } catch(Exception ex) {OnMediaReady(board,()=>Notice("Не удалось добавить файл. "+ex.Message));}
        }
        void OnMediaReady(Board board,Action action) {
            if(IsDisposed||!IsHandleCreated)return;
            if(InvokeRequired) {
                try {BeginInvoke(new Action(()=>OnMediaReady(board,action)));}
                catch(InvalidOperationException) {}
                return;
            }
            if(page==ScreenPage.Board&&surface.Board==board&&!presenting)action();
        }
        void InsertMediaMark(Mark mark,bool previewVideo) {
            surface.Add(mark);
            ChooseTool("select");
            if(previewVideo&&BoardMedia.IsVideo(mark))OpenWebPage(mark);
        }
        void SaveAttachment(Mark mark) {
            var destination=FileSheet.SaveAttachment(this,Path.GetFileName(mark.Title));
            if(destination==null)return;
            try {File.WriteAllBytes(destination,Convert.FromBase64String(mark.Text));}
            catch(Exception ex){Notice("Не удалось сохранить файл. "+ex.Message);}
        }
    }
}
