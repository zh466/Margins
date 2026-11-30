using System;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Polya {
    static class BoardFonts {
        sealed class ResourceFace {
            readonly PrivateFontCollection collection;
            public readonly FontFamily Family;
            public ResourceFace(string file) {
                using(var data=Assembly.GetExecutingAssembly().GetManifestResourceStream("Polya.Font."+file)) {
                    if(data==null)return;
                    var bytes=new byte[data.Length];
                    int length=0;
                    while(length<bytes.Length) {
                        int count=data.Read(bytes,length,bytes.Length-length);
                        if(count==0)return;
                        length+=count;
                    }
                    // GDI+ needs the font buffer for the lifetime of the collection.
                    var buffer=Marshal.AllocCoTaskMem(bytes.Length);
                    try {
                        Marshal.Copy(bytes,0,buffer,bytes.Length);
                        collection=new PrivateFontCollection();collection.AddMemoryFont(buffer,bytes.Length);
                        var families=collection.Families;
                        if(families.Length>0)Family=families[0];
                    } catch(ArgumentException) {Marshal.FreeCoTaskMem(buffer);}
                }
            }
        }
        static readonly ResourceFace Regular=new ResourceFace("Manrope-Regular.ttf"),
            Strong=new ResourceFace("Manrope-SemiBold.ttf");
        public static Font Create(float size,bool bold) {
            var face=bold?Strong:Regular;
            if(face.Family!=null) {
                var style=face.Family.IsStyleAvailable(FontStyle.Regular)?FontStyle.Regular:FontStyle.Bold;
                return new Font(face.Family,size,style,GraphicsUnit.Pixel);
            }
            return new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        }
    }
}
