using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace Polya {
    static class BoardMedia {
        public const int FileLimit=16*1024*1024;
        const string PlayerHost="https://margins-video.test/";
        public static readonly Uri PlayerAddress=new Uri(PlayerHost+"player.html");
        static readonly HttpClient remote=new HttpClient(new HttpClientHandler{UseCookies=false,MaxAutomaticRedirections=5});

        public static string VideoType(string name) {
            switch(Extension(name)) {
                case ".mp4":case ".m4v":return "video/mp4";
                case ".webm":return "video/webm";
                case ".ogv":return "video/ogg";
                default:return null;
            }
        }
        static string Extension(string name) {
            try {return Path.GetExtension(name??"").ToLowerInvariant();}
            catch(ArgumentException) {return "";}
        }
        public static bool IsImage(string name) {
            switch(Extension(name)) {
                case ".png":case ".jpg":case ".jpeg":case ".bmp":case ".gif":case ".tif":case ".tiff":return true;
                default:return false;
            }
        }
        public static bool IsVideo(Mark mark) {
            return mark.Kind=="attachment"&&VideoType(mark.Title)!=null;
        }
        public static Mark Attachment(string name,PointF center,byte[] bytes) {
            bool video=VideoType(name)!=null;
            float w=video?520:320,h=video?347:80;
            return Mark.Make("attachment",video?center.X-w/2:center.X,video?center.Y-h/2:center.Y,
                w,h,name,Convert.ToBase64String(bytes));
        }
        public static async Task<Mark> Download(Uri uri,PointF center) {
            string name=Path.GetFileName(uri.AbsolutePath);
            using(var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(20)))
            using(var response=await remote.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,deadline.Token).ConfigureAwait(false)) {
                response.EnsureSuccessStatusCode();
                var type=response.Content.Headers.ContentType;
                if(type!=null&&String.Equals(type.MediaType,"text/html",StringComparison.OrdinalIgnoreCase))return null;
                if(response.Content.Headers.ContentLength>FileLimit)throw new IOException("Поддерживаются файлы до 16 МБ.");
                using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using(var stream=new MemoryStream()) {
                    var chunk=new byte[64*1024];
                    int read;
                    while((read=await input.ReadAsync(chunk,0,chunk.Length,deadline.Token).ConfigureAwait(false))>0) {
                        if(stream.Length+read>FileLimit)throw new IOException("Поддерживаются файлы до 16 МБ.");
                        stream.Write(chunk,0,read);
                    }
                    if(IsImage(name)) {stream.Position=0;return LessonArt.Worksheet(stream,center,name);}
                    return Attachment(name,center,stream.ToArray());
                }
            }
        }
        public static void ServePlayer(CoreWebView2 web,Mark mark) {
            var data=Convert.FromBase64String(mark.Text??"");
            var mime=VideoType(mark.Title);
            if(data.Length==0||data.Length>FileLimit||mime==null)throw new FormatException("Видео недоступно.");
            var html=Encoding.UTF8.GetBytes("<!doctype html><html lang='ru'><meta charset='utf-8'><title>Видео</title>"+
                "<style>html,body,video{width:100%;height:100%;margin:0;background:#181818}video{object-fit:contain}</style>"+
                "<video controls playsinline preload='metadata' src='/clip' aria-label='Видео с доски'></video></html>");
            web.AddWebResourceRequestedFilter(PlayerHost+"*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
            web.WebResourceRequested+=(s,e)=>{
                var env=web.Environment;
                if(e.Request.Uri==PlayerAddress.AbsoluteUri) {
                    e.Response=env.CreateWebResourceResponse(new MemoryStream(html),200,"OK",
                        "Content-Type: text/html; charset=utf-8\r\nContent-Security-Policy: default-src 'none'; media-src 'self'; style-src 'unsafe-inline'");
                    return;
                }
                if(e.Request.Uri!=PlayerHost+"clip") {
                    e.Response=env.CreateWebResourceResponse(null,404,"Not Found","");return;
                }
                int begin=0,end=data.Length-1;
                bool partial=e.Request.Headers.Contains("Range");
                if(partial&&!ByteRange(e.Request.Headers.GetHeader("Range"),data.Length,out begin,out end)) {
                    e.Response=env.CreateWebResourceResponse(null,416,"Range Not Satisfiable","Content-Range: bytes */"+data.Length);return;
                }
                int length=end-begin+1;
                string headers="Content-Type: "+mime+"\r\nAccept-Ranges: bytes\r\nContent-Length: "+length;
                if(partial)headers+="\r\nContent-Range: bytes "+begin+"-"+end+"/"+data.Length;
                e.Response=env.CreateWebResourceResponse(new MemoryStream(data,begin,length,false),partial?206:200,
                    partial?"Partial Content":"OK",headers);
            };
        }
        internal static bool ByteRange(string text,int length,out int begin,out int end) {
            begin=0;end=length-1;
            if(length<=0||!text.StartsWith("bytes=",StringComparison.OrdinalIgnoreCase))return false;
            var sides=text.Substring(6).Split('-');
            if(sides.Length!=2)return false;
            long first,last;
            if(sides[0].Length==0)
                return Int64.TryParse(sides[1],NumberStyles.None,CultureInfo.InvariantCulture,out last)&&last>0&&
                    (begin=(int)Math.Max(0,length-last))<=end;
            if(!Int64.TryParse(sides[0],NumberStyles.None,CultureInfo.InvariantCulture,out first)||first>=length)return false;
            begin=(int)first;
            if(sides[1].Length==0)return true;
            if(!Int64.TryParse(sides[1],NumberStyles.None,CultureInfo.InvariantCulture,out last)||last<first)return false;
            end=(int)Math.Min(last,length-1);return true;
        }
    }
}
