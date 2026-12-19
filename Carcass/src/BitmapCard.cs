using System;
using System.Linq;
using UnityEngine;

namespace Carcass.ClientSide
{
    // One point-filtered, opaque texture per visible panel. Re-upload only when
    // the displayed text (including the selection marker or countdown) changes.
    sealed class BitmapCard
    {
        const int Padding=7, Advance=6, LineHeight=11;
        static readonly Color32 Paper=new(21,27,32,255), Ink=new(248,248,241,255), Accent=new(255,215,115,255);
        Texture2D texture;
        string cached;
        int width,height;

        public void Release()
        {
            if(texture) UnityEngine.Object.Destroy(texture);
            texture=null;
            cached=null;
        }

        public void Draw(string text,float center,float maxHeight)
        {
            if(!texture || text!=cached) UpdateTexture(text);
            int sw=Screen.width, sh=Screen.height;
            float scale=Math.Min(Math.Max(1f,MathF.Round(sh/450f)),
                Math.Min((sw-8f)/width,sh*maxHeight/height));
            if(scale<=0) return;
            if(scale>=1) scale=MathF.Floor(scale);
            float w=width*scale, h=height*scale;
            var rect=new Rect(MathF.Round((sw-w)/2),MathF.Round(sh*center-h/2),w,h);
            GUI.DrawTexture(rect,texture,ScaleMode.StretchToFill,false);
        }

        void UpdateTexture(string text)
        {
            cached=null;
            var lines=text.Split('\n');
            width=2*Padding+Advance*lines.Max(line=>line.Length);
            height=2*Padding+LineHeight*(lines.Length-1)+7;
            var pixels=new Color32[width*height];
            Array.Fill(pixels,Paper);
            for(int line=0;line<lines.Length;line++) {
                string s=lines[line];
                var ink=line==0 || s.StartsWith('▶')?Accent:Ink;
                for(int i=0;i<s.Length;i++) {
                    if(s[i]==' ') continue;
                    ulong bits=Glyph(s[i]);
                    // Glyph bytes run top to bottom. Unity starts its pixel array at bottom left.
                    int dst=(height-1-Padding-line*LineHeight)*width+Padding+i*Advance;
                    for(int y=0;y<7;y++,dst-=width) {
                        int mask=(int)(bits>>(8*(6-y))) & 31;
                        for(int x=0;x<5;x++)
                            if((mask & (16>>x))!=0) pixels[dst+x]=ink;
                    }
                }
            }
            if(texture && (texture.width!=width || texture.height!=height) && !texture.Reinitialize(width,height))
                Release();
            if(!texture) texture=new Texture2D(width,height,TextureFormat.RGBA32,false);
            texture.filterMode=FilterMode.Point;
            texture.wrapMode=TextureWrapMode.Clamp;
            texture.SetPixels32(pixels);
            texture.Apply(false,false);
            cached=text;
        }

        // Original 5x7 capitals. Each byte describes a row, with bit 4 on the left.
        static ulong Glyph(char c) => char.ToUpperInvariant(c) switch {
            'А' or 'A'=>0x0E11111F111111, 'Б'=>0x1F10101E11111E, 'В' or 'B'=>0x1E11111E11111E,
            'Г'=>0x1F101010101010, 'Д'=>0x060A0A0A0A1F11, 'Е' or 'E'=>0x1F10101E10101F,
            'Ё'=>0x0A001F101E101F, 'Ж'=>0x1515150E151515, 'З'=>0x0E11010601110E,
            'И'=>0x11111315191111, 'Й'=>0x0A041113151911, 'К' or 'K'=>0x11121418141211,
            'Л'=>0x07090909090911, 'М' or 'M'=>0x111B1515111111, 'Н' or 'H'=>0x1111111F111111,
            'О' or 'O'=>0x0E11111111110E, 'П'=>0x1F111111111111, 'Р' or 'P'=>0x1E11111E101010,
            'С' or 'C'=>0x0E11101010110E, 'Т' or 'T'=>0x1F040404040404, 'У'=>0x1111110F01020C,
            'Ф'=>0x040E1515150E04, 'Х' or 'X'=>0x11110A040A1111, 'Ц'=>0x12121212121F01,
            'Ч'=>0x1111110F010101, 'Ш'=>0x1515151515151F, 'Щ'=>0x15151515151F01,
            'Ъ'=>0x1C040407050507, 'Ы'=>0x1111111D15151D, 'Ь'=>0x1010101E11111E,
            'Э'=>0x0E11010F01110E, 'Ю'=>0x1215151D151512, 'Я'=>0x0F11110F050911,
            'D'=>0x1E11111111111E, 'F'=>0x1F10101E101010, 'G'=>0x0E11101711110E,
            'I'=>0x0E04040404040E, 'N'=>0x11191915131311, 'R'=>0x1E11111E141211,
            'S'=>0x0F10100E01011E,
            '0'=>0x0E11131519110E, '1'=>0x040C040404040E, '2'=>0x0E11010204081F,
            '3'=>0x1E01010E01011E, '4'=>0x02060A121F0202, '5'=>0x1F10101E01011E,
            '6'=>0x0608101E11110E, '7'=>0x1F010204080808, '8'=>0x0E11110E11110E,
            '9'=>0x0E11110F01020C,
            ','=>0x00000000000408, '.'=>0x00000000000004, '·'=>0x00000004000000,
            '…'=>0x00000000000015, '/'=>0x01010204081010,
            '↑'=>0x040E1504040404, '↓'=>0x04040404150E04, '←'=>0x0004081F080400,
            '→'=>0x0004021F020400, '▶'=>0x10181C1E1C1810,
            _=>0x0E110102040004 // ?
        };
    }
}
