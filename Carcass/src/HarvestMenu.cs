using System;
using System.Globalization;
using System.Collections.Generic;
using System.Text;
using Il2Cpp;
using UnityEngine;

namespace Carcass.ClientSide
{
    public static partial class Harvest
    {
        static readonly string[] Labels={"Мясо, кг","Шкура","Кишки","Пух","Коготь"};

        static string Amount(int slot,int n) => slot==0
            ? ((decimal)n/Species.MeatUnitsPerKg).ToString("0.##",CultureInfo.InvariantCulture).Replace('.',',')
            : n.ToString(CultureInfo.InvariantCulture);

        static string AnimalName(string prefab) => Species.Group(prefab) switch {
            "deer"=>prefab=="WILDLIFE_Doe"?"Лань":"Олень","wolf"=>"Волк","bear"=>"Медведь","moose"=>"Лось",
            "rabbit"=>"Заяц","bird"=>"Куропатка","cougar"=>"Пума",_=>"Туша"
        };

        internal static string DisplayName(Body b) => AnimalName(b.Prefab);

        static void UpdateSelection(Body body)
        {
            for(int i=0;i<take.Length;i++) take[i]=Math.Min(take[i],body.Left[i]);
            if (body.Left[row]==0) row=Array.FindIndex(body.Left,n=>n>0);
            if(Press(KeyCode.UpArrow) || Press(KeyCode.DownArrow)) {
                int step=Input.GetKeyDown(KeyCode.UpArrow)?-1:1;
                do {row=(row+step+Species.Slots)%Species.Slots;} while(body.Left[row]==0);
            }
            int stepSize=row==0 && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) ? Species.MeatUnitsPerKg : 1;
            if(Press(KeyCode.Home)) take[row]=0;
            if(Press(KeyCode.End)) take[row]=body.Left[row];
            if(Press(KeyCode.LeftArrow)) take[row]=Math.Max(0,take[row]-stepSize);
            if(Press(KeyCode.RightArrow)) take[row]=Math.Min(body.Left[row],take[row]+stepSize);
        }

        static readonly BitmapCard menuCard=new(), noticeCard=new();
        static bool reportedMenu, reportedFailure;
        static float retryDraw;

        static void ReleaseMenu()
        {
            menuCard.Release();
            noticeCard.Release();
            reportedFailure=false;
            retryDraw=0;
        }

        static string MenuText(Body body,float now)
        {
            var text=new StringBuilder("Разделка  ·  ").Append(AnimalName(body.Prefab)).Append("\n\n");
            var stock=Species.Stock(body.Prefab);
            for(int i=0;i<Species.Slots;i++) {
                if(stock[i]==0) continue;
                text.Append(i==row?"▶ ":"  ").Append(Labels[i].PadRight(10))
                    .Append(Amount(i,take[i])).Append(" из ").Append(Amount(i,body.Left[i])).Append('\n');
            }
            text.Append('\n').Append(Species.NeedsBlade(take)?"Нужен нож или топор":"Руками")
                .Append("   ·   ").Append(Species.Seconds(take)).Append(" с\n\n");
            if(Pending==null)
                text.Append("↑ ↓  Выбрать часть     ← →  Количество\nShift  Шаг 1 кг     Home / End  Ничего / Всё\nEnter  Начать     G / Backspace  Закрыть");
            else if(Pending.Token==Guid.Empty) text.Append("Запрос хосту…     G / Backspace  Отменить");
            else if(work.State.Finishing) text.Append("Получение добычи…");
            else text.Append("Разделка…  ").Append(Mathf.CeilToInt(Mathf.Max(0,due-now))).Append(" с     G / Backspace  Отменить");
            return text.ToString();
        }

        public static void Draw()
        {
            if(session==null || (opened==null && focus==null && notice==null)) return;
            float now=Now;
            if(now<retryDraw) return;
            try {
                if(Event.current?.type!=EventType.Repaint) return;
                bool showNotice=notice!=null && now<noticeEnd;
                Body body=null;
                var id=opened??focus;
                if(id!=null) body=session.Bodies.GetValueOrDefault(id)??stuns.GetValueOrDefault(id)?.Body;
                // SkyCoop also polls the network and updates its UI after our
                // Update prefix. Repaint must not resurrect a stale action prompt.
                var pm=GameManager.GetPlayerManagerComponent();
                if(body!=null && (native!=null || !Playable() || !Eligible(pm))) body=null;
                if(body!=null && opened==null && (!StillInFocus(body) || (Views[body.Id].IsRabbit &&
                    (carry!=null || RabbitUnsettled(body.Id) || !RabbitInput(pm,Views[body.Id]))))) body=null;
                string status=null;
                if(native!=null && opened!=null && work!=null && NativeControl(owner))
                    status=Pending.Token==Guid.Empty?"Запрос хосту…":work.State.Finishing?"Получение добычи…":
                        "Разделка…  "+Mathf.CeilToInt(Mathf.Max(0,due-now))+" с";
                if(body==null && !showNotice && status==null) return;

                var tint=GUI.color;
                var matrix=GUI.matrix;
                int depth=GUI.depth;
                bool enabled=GUI.enabled;
                try {
                    GUI.enabled=true;
                    GUI.matrix=Matrix4x4.identity;
                    GUI.color=Color.white;
                    GUI.depth=-100;
                    if(body!=null && opened!=null) {
                        menuCard.Draw(MenuText(body,now),0.50f,0.70f);
                        if(!reportedMenu) {
                            reportedMenu=true;
                            SkyCoop.Logger.Log(ConsoleColor.Gray,$"Carcass: bitmap menu drawn, {Screen.width}x{Screen.height}, {body.Prefab}, Left=[{string.Join(",",body.Left)}], row={row}");
                        }
                    } else if(body!=null) {
                        string prompt=stuns.ContainsKey(body.Id) ? "Заяц   ·   Взять в руки (ЛКМ)" :
                            body.Prefab=="WILDLIFE_Rabbit" ? "Заяц   ·   "+(body.WholeRabbit?"Взять тушку":"Разделать тушку")+" (ЛКМ)\nShift+G   Разделать на земле" :
                            "Разделать   ·   "+AnimalName(body.Prefab)+"\nShift+G   Запасное меню";
                        menuCard.Draw(prompt,0.68f,0.16f);
                    }
                    if(showNotice) noticeCard.Draw(notice,0.90f,0.16f);
                    else if(status!=null) noticeCard.Draw(status,0.90f,0.16f);
                } finally {
                    GUI.depth=depth;
                    GUI.color=tint;
                    GUI.matrix=matrix;
                    GUI.enabled=enabled;
                }
                reportedFailure=false;
            } catch(Exception e) {
                retryDraw=now+5;
                if(!reportedFailure) {
                    reportedFailure=true;
                    Log(new InvalidOperationException($"Bitmap harvest UI (body={opened??focus}, row={row})",e));
                }
            }
        }
    }
}
