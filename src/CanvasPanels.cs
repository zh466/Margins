using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Polya {
    sealed partial class Workspace {
        Control canvasPanel;
        RichTextBox textInput;
        Mark textMark;
        float canvasPanelWidth;

        internal void ShowCanvasPanel(Control panel,float width) {
            FinishText(true);
            CloseCanvasPanel();
            StopZoom();
            popup=null;
            canvasPanel=panel;canvasPanelWidth=width;
            Controls.Add(panel);
            PositionCanvasPanel();panel.BringToFront();panel.Show();
            Invalidate();
        }
        void PositionCanvasPanel() {
            if(canvasPanel!=null) {
                int gap=(int)(12*scale),top=(int)(72*scale);
                int width=Math.Min((int)(canvasPanelWidth*scale),Math.Max(1,ClientSize.Width-gap*2));
                var bounds=new Rectangle(ClientSize.Width-width-gap,top,width,Math.Max(1,ClientSize.Height-top-gap));
                if(canvasPanel.Bounds!=bounds)canvasPanel.Bounds=bounds;
            }
            PositionBrowser();
        }
        void PositionBrowser() {
            if(browserHost==null||resizingBrowser)return;
            if(popup!=null&&popup!="study"){if(browserHost.Visible)browserHost.Hide();AlignWebInk();return;}
            var bounds=BrowserAnchored?BrowserBounds():browserFloatingBounds;
            if(bounds.IsEmpty) {
                int width=(int)(Math.Min(620,screenW*.55f)*scale);
                bounds=new Rectangle(ClientSize.Width-width-12,72,width,Math.Max(180,ClientSize.Height-84));
                if(!BrowserAnchored)browserFloatingBounds=bounds;
            }
            int gap=(int)Math.Round(12*scale);
            int rightLimit=canvasPanel!=null?canvasPanel.Left-gap:
                popup=="study"?ClientSize.Width-(int)Math.Ceiling(286*scale):ClientSize.Width;
            if(browserFit==1&&!browserWasPinned&&!BrowserAnchored&&browserChrome!=null&&browserChrome.View.CoreWebView2!=null)
                browserFloatingZoom=browserChrome.View.ZoomFactor;
            browserFit=1;
            if((canvasPanel!=null||popup=="study")&&bounds.Right>rightLimit) {
                int left=Math.Min((int)Math.Round(244*scale),Math.Max(gap,rightLimit-(int)(275*scale)));
                int room=Math.Max(1,rightLimit-left);
                browserFit=Math.Min(1,room/(float)bounds.Width);
                bounds.Width=Math.Max(1,(int)Math.Round(bounds.Width*browserFit));
                bounds.Height=Math.Max(1,(int)Math.Round(bounds.Height*browserFit));
                bounds.X=Math.Max(left,Math.Min(bounds.X,rightLimit-bounds.Width));
            }
            SetBrowserBounds(browserHost,bounds);
            float factor=BrowserDisplayScale();
            if(browserChrome!=null)browserChrome.Apply(factor*scale,scale,factor*(BrowserAnchored?browserMark.BrowserPageZoom??1:browserFloatingZoom),BrowserAnchored||browserFit<1);
            browserWasPinned=BrowserAnchored;
            if(!browserHost.Visible)browserHost.Show();
            if(canvasPanel!=null)canvasPanel.BringToFront();
            AlignWebInk();
        }
        internal void DetachCanvasPanel(Control panel) {
            if(panel==null||canvasPanel!=panel)return;
            canvasPanel=null;Controls.Remove(panel);PositionBrowser();Invalidate();
        }
        internal void CloseCanvasPanel() {
            var panel=canvasPanel;
            if(panel==null)return;
            DetachCanvasPanel(panel);panel.Dispose();
        }
        void CloseBrowser() {
            var panel=browserHost;
            if(panel==null)return;
            browserHost=null;browserMark=null;resizingBrowser=false;browserFit=1;browserFloatingZoom=1;browserWasPinned=false;browserFloatingBounds=Rectangle.Empty;
            surface.ActiveBrowserMark=null;
            if(browserInk!=null){browserInk.Dispose();browserInk=null;}
            var webView=panel.Controls.OfType<WebView2>().FirstOrDefault();
            if(webView!=null) {
                try {webView.Dispose();}
                catch(InvalidCastException) {panel.Controls.Remove(webView);}
            }
            panel.Dispose();
            if(browserChrome!=null){browserChrome.Dispose();browserChrome=null;}
            Invalidate();
        }

        void EditTextOnCanvas(Mark mark) {
            FinishText(true);
            var area=surface.ScreenRect(mark.Bounds);
            int left=Math.Max(4,Math.Min(ClientSize.Width-165,(int)((area.Left+18*surface.Board.Zoom)*scale)));
            int top=Math.Max(113,(int)((area.Top+13*surface.Board.Zoom)*scale));
            top=Math.Min(ClientSize.Height-76,top);
            textMark=mark;
            editingFormat=(mark.Format??new TextFormat()).Copy();
            textInput=new RichTextBox {
                BorderStyle=BorderStyle.None,DetectUrls=false,MaxLength=Int32.MaxValue,WordWrap=true,
                Font=new Font("Segoe UI",Math.Max(8,12*surface.Board.Zoom*scale),GraphicsUnit.Point),
                ForeColor=Art.Ink,BackColor=Art.ColorOf(surface.Board.Background,Art.White),
                Bounds=new Rectangle(left,top,Math.Max(100,Math.Min(ClientSize.Width-left-8,(int)((mark.W-42)*surface.Board.Zoom*scale))),
                    Math.Max(68,Math.Min(ClientSize.Height-top-8,(int)(Math.Max(125,area.Height)*scale)))),
                Text=mark.Text??""
            };
            textInput.KeyDown+=(s,e)=>{
                if(TextFormatShortcut(e))return;
                if(e.KeyCode==Keys.Escape||e.Control&&e.KeyCode==Keys.Enter) {
                    e.SuppressKeyPress=true;
                    FinishText(e.KeyCode!=Keys.Escape);
                }
            };
            textInput.TextChanged+=(s,e)=>RecordSession();
            Controls.Add(textInput);textInput.BringToFront();
            CreateTextBar();TextStyleChanged();textInput.Focus();textInput.SelectionStart=textInput.TextLength;
            surface.TextBeingEdited=mark;Invalidate();
        }
        void FinishText(bool save) {
            var editor=textInput;
            if(editor==null)return;
            var mark=textMark;
            var content=editor.Text;
            var format=editingFormat;
            var font=editor.Font;
            textInput=null;textMark=null;editingFormat=null;surface.TextBeingEdited=null;
            if(textMenu!=null){textMenu.Dispose();textMenu=null;}
            if(textBar!=null){textBar.Dispose();textBar=null;}
            editor.Dispose();font.Dispose();
            if(!save)RecordSession();
            if(save&&String.IsNullOrWhiteSpace(content)&&String.IsNullOrWhiteSpace(mark.Title))surface.Delete(mark);
            if(save&&(!String.IsNullOrWhiteSpace(content)||!String.IsNullOrWhiteSpace(mark.Title))&&(mark.Text!=content||!Art.SameTextFormat(mark.Format,format))) {
                var next=mark.Copy();next.Text=content;next.Format=format;
                CommitEditedMark(mark,next);
            }
            Invalidate();
        }

        async void OpenWebPage(Mark mark) {
            bool video=BoardMedia.IsVideo(mark);
            Uri address=BoardMedia.PlayerAddress;
            if(!video&&!Dialogs.Url(mark.Text,out address))return;
            var holder=new BrowserPanel{BackColor=Art.White};
            var ink=video?null:new LiveWebInk(this);
            var header=new FlowLayoutPanel{Dock=DockStyle.Top,Height=(int)(55*scale),WrapContents=false,AutoScroll=true,BackColor=Art.Sidebar};
            var browser=new WebView2{Dock=DockStyle.Fill};
            var loading=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Text=video?"Открываю видео…":"Загрузка страницы…"};
            var close=new SheetButton("×",false){Width=39,Height=35,AccessibleName="Закрыть страницу"};
            var back=new SheetButton("Назад",false){Width=76,Height=35};
            var capture=new SheetButton("На доску",false){Width=91,Height=35,Enabled=false};
            var pin=new SheetButton(mark.PinnedWeb?"Открепить":"Закрепить",false){Width=91,Height=35};
            var annotate=new SheetButton("Рисовать",false){Width=86,Height=35,Enabled=false};
            var inkStyle=new SheetButton("Перо",false){Width=65,Height=35,Enabled=false,AccessibleName="Настройки пера"};
            var undoInk=new SheetButton("↶",false){Width=31,Height=35,Enabled=false,AccessibleName="Отменить линию на странице"};
            bool hasDocument=false;
            var move=new Label{Text="⠿",Width=29,Height=35,TextAlign=ContentAlignment.MiddleCenter,Cursor=Cursors.SizeAll,
                AccessibleName="Переместить браузер"};
            tips.SetToolTip(move,"Перетащить браузер");
            header.Controls.AddRange(video?new Control[]{close}:new Control[]{close,move,back,pin,annotate,inkStyle,undoInk,capture});
            if(!video)AddBrowserMoveHandle(move,holder,mark,browser);
            pin.Click+=(s,e)=>{
                if(browserMark.PinnedWeb) {
                    browserFloatingBounds=BrowserBounds();
                    browserFloatingZoom=browserMark.BrowserPageZoom??1;
                    StoreBrowser(mark,m=>{m.PinnedWeb=false;m.W=285;m.H=94;});
                    PositionCanvasPanel();
                } else PinBrowser(mark,browserFloatingBounds,browser.Source??address);
                pin.Text=browserMark.PinnedWeb?"Открепить":"Закрепить";
            };
            string currentPage=address.AbsoluteUri;
            Action loadPageInk=()=>{
                Mark[] strokes=null;
                float[][] legacy=null;
                if(browserMark.WebStrokes!=null)browserMark.WebStrokes.TryGetValue(currentPage,out strokes);
                if(strokes==null&&browserMark.PageAnnotations!=null)browserMark.PageAnnotations.TryGetValue(currentPage,out legacy);
                if(strokes==null&&legacy==null&&currentPage==mark.Text)legacy=mark.WebInk;
                AlignWebInk();ink.LoadStrokes(strokes,legacy);AlignWebInk();
                undoInk.Enabled=ink.CanUndo;
            };
            if(ink!=null)ink.Commit+=strokes=>{
                if(!browserMark.PinnedWeb||!surface.Board.Marks.Contains(browserMark))
                    PinBrowser(browserMark,browserMark.PinnedWeb?holder.Bounds:browserFloatingBounds,new Uri(currentPage));
                StoreBrowser(browserMark,m=>{
                    var all=m.WebStrokes==null?new System.Collections.Generic.Dictionary<string,Mark[]>():
                        new System.Collections.Generic.Dictionary<string,Mark[]>(m.WebStrokes);
                    all[currentPage]=strokes;m.WebStrokes=all;
                });
                undoInk.Enabled=ink.CanUndo;
                pin.Text="Открепить";
            };
            undoInk.Click+=(s,e)=>ink.Undo();
            annotate.Click+=(s,e)=>{
                ink.SetMode(!ink.Drawing);
                annotate.Text=ink.Drawing?"Указатель":"Рисовать";
                AlignWebInk();
            };
            inkStyle.Click+=(s,e)=>{
                if(!ink.Drawing)annotate.PerformClick();
                ChooseTool("pen");Invalidate();
            };
            close.Click+=(s,e)=>CloseBrowser();
            back.Click+=(s,e)=>{if(browser.CanGoBack)browser.GoBack();};
            capture.Click+=async (s,e)=>{
                capture.Enabled=false;
                try {
                    using(var bytes=new MemoryStream()) {
                        await browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,bytes);
                        if(holder.IsDisposed||bytes.Length==0)return;
                        bytes.Position=0;
                        var screenshot=bytes.ToArray();
                        holder.BeginInvoke(new Action(()=>{
                            if(holder.IsDisposed)return;
                            using(var raw=new MemoryStream(screenshot))
                            using(var source=Image.FromStream(raw))
                            using(var bitmap=new Bitmap(source))
                            using(var copy=new MemoryStream()) {
                                using(var g=Graphics.FromImage(bitmap))ink.DrawOn(g,bitmap.Width,bitmap.Height);
                                bitmap.Save(copy,System.Drawing.Imaging.ImageFormat.Png);copy.Position=0;
                                surface.Add(LessonArt.Worksheet(copy,surface.Center(),browser.Source.Host));
                            }
                        }));
                    }
                } catch(Exception) {if(!holder.IsDisposed)Notice("Не удалось перенести снимок страницы.");}
                finally {if(!holder.IsDisposed)capture.Enabled=true;}
            };
            holder.Controls.Add(browser);holder.Controls.Add(loading);holder.Controls.Add(header);
            FinishText(true);
            CloseCanvasPanel();CloseBrowser();StopZoom();popup=null;
            browserHost=holder;browserMark=mark;browserInk=ink;surface.ActiveBrowserMark=mark;
            browserChrome=new BrowserChrome(holder,header,browser,move);
            Controls.Add(holder);holder.BringToFront();
            if(!video)AddBrowserGrip(holder,mark,browser);
            PositionBrowser();Invalidate();
            try {
                var profile=recoveryAllowed?Path.Combine(ProfileRoot,"WebView2"):
                    Path.Combine(Path.GetTempPath(),"Margins-Studio-WebView2-QA");
                var environment=await CoreWebView2Environment.CreateAsync(null,profile);
                if(holder.IsDisposed)return;
                await browser.EnsureCoreWebView2Async(environment);
                if(holder.IsDisposed)return;
                var web=browser.CoreWebView2;
                web.Settings.AreHostObjectsAllowed=false;
                web.Settings.IsWebMessageEnabled=false;
                web.Settings.AreDefaultScriptDialogsEnabled=false;
                web.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
                web.DownloadStarting+=(sender,args)=>{args.Handled=true;args.Cancel=true;};
                web.NewWindowRequested+=(s,e)=>e.Handled=true;
                if(video) {
                    web.Settings.AreDevToolsEnabled=false;
                    web.Settings.AreDefaultContextMenusEnabled=false;
                    BoardMedia.ServePlayer(web,mark);
                }
                web.NavigationStarting+=(s,e)=>{Uri target;e.Cancel=video?e.Uri!=address.AbsoluteUri:!Dialogs.Url(e.Uri,out target);};
                web.SourceChanged+=(sender,args)=>{
                    if(video||holder.IsDisposed||browserHost!=holder)return;
                    Uri url;
                    if(Dialogs.Url(web.Source,out url)) {
                        currentPage=url.AbsoluteUri;
                        loadPageInk();
                    }
                };
                web.NavigationCompleted+=(s,e)=>{
                    if(holder.IsDisposed||browserHost!=holder)return;
                    if(!e.IsSuccess&&(hasDocument||e.WebErrorStatus==CoreWebView2WebErrorStatus.OperationCanceled))return;
                    hasDocument=e.IsSuccess;
                    capture.Enabled=inkStyle.Enabled=annotate.Enabled=e.IsSuccess;
                    if(e.IsSuccess) {loading.Visible=false;browser.Visible=true;if(!video)loadPageInk();}
                    else {browser.Visible=false;loading.Visible=true;loading.Text="Не удалось открыть страницу. Проверьте адрес и подключение.";}
                };
                PositionBrowser();
                web.Navigate(address.AbsoluteUri);
            } catch(Exception) {
                if(!holder.IsDisposed)loading.Text=video?"Не удалось открыть видео. Проверьте файл и WebView2.":"Встроенный просмотр недоступен. Проверьте установку Microsoft Edge WebView2 Runtime.";
            }
        }
    }
}
