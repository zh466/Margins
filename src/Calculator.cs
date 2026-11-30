using System;
using System.Drawing;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Polya {
    sealed class CalculatorWindow : Sheet {
        static readonly CultureInfo Numbers=CultureInfo.InvariantCulture;
        static readonly Color Lcd=Art.C("#EEF1E5"), LcdInk=Art.C("#20271E");
        readonly TextBox input,result;
        readonly ComboBox units,operation,notation,precision;
        readonly DiagramPane body;
        readonly Panel displayMenu;
        readonly ListBox replay;
        readonly Label indicators,menuTitle,modeHint;
        readonly List<Calculation> history=new List<Calculation>();
        readonly Dictionary<DeviceKey,string> alternate=new Dictionary<DeviceKey,string>();
        readonly DeviceKey shiftKey;
        double ans,memory,variable;
        bool shifted,fraction,resultReady;
        int historyIndex;
        string screen="calculate";

        sealed class Calculation {
            public string Expression,Result;
            public int Mode;
            public double Value;
            public override string ToString(){return Expression+"  =  "+Result;}
        }

        public CalculatorWindow():base("Инженерный калькулятор","Enter вычисляет · ↑ и ↓ открывают историю",400,610) {
            body=Put(new DiagramPane{BackColor=Art.White},12,92,376,508);
            body.Render=(g,r)=>{
                Art.Round(g,new RectangleF(1,1,r.Width-2,r.Height-2),16,Art.C("#2B2C29"));
                Art.Round(g,new RectangleF(17,37,r.Width-34,117),8,Lcd,Art.C("#151713"));
                Art.Label(g,"Margins Scientific",18,8,312,24,13,Art.White,true);
            };
            var ink=LcdInk;
            indicators=new Label{BackColor=Lcd,ForeColor=ink,Font=new Font("Consolas",9),AccessibleName="Режим калькулятора"};
            input=new TextBox{BackColor=Lcd,ForeColor=ink,BorderStyle=BorderStyle.None,Font=new Font("Consolas",14),
                MaxLength=512,AccessibleName="Выражение"};
            result=new TextBox{BackColor=Lcd,ForeColor=ink,BorderStyle=BorderStyle.None,Font=new Font("Consolas",18),ReadOnly=true,
                TextAlign=HorizontalAlignment.Right,AccessibleName="Результат",TabStop=false,Text="0"};
            Place(indicators,27,45,320,19);Place(input,27,71,321,26);Place(result,27,105,321,31);
            result.DoubleClick+=(s,e)=>ToggleFraction();

            displayMenu=new Panel{BackColor=Lcd,Visible=false};
            Place(displayMenu,24,43,328,104);
            menuTitle=new Label{Left=5,Top=2,Width=314,Height=22,ForeColor=ink,Font=new Font("Segoe UI",10,FontStyle.Bold)};
            displayMenu.Controls.Add(menuTitle);
            modeHint=new Label{Left=5,Top=61,Width=318,Height=37,ForeColor=ink};
            displayMenu.Controls.Add(modeHint);
            units=MenuSelect("Единицы угла",5,28,155,new[]{"Градусы (DEG)","Радианы (RAD)","Грады (GRAD)"});
            notation=MenuSelect("Запись результата",169,28,155,new[]{"Авто","Фикс. знаков","Научная","Инженерная"});
            precision=MenuSelect("Число знаков",169,65,155,Enumerable.Range(0,10).Select(i=>i+" знаков").ToArray());
            precision.SelectedIndex=6;
            operation=MenuSelect("Режим вычисления",5,29,318,new[]{"Вычисление выражения","Среднее арифметическое","Стандартное отклонение σ","Корень уравнения f(x) = 0"});
            replay=new ListBox{Left=5,Top=26,Width=318,Height=76,BorderStyle=BorderStyle.None,BackColor=Lcd,ForeColor=ink,
                AccessibleName="История вычислений",IntegralHeight=false};
            displayMenu.Controls.Add(replay);
            replay.DoubleClick+=(s,e)=>RecallSelected();
            replay.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){RecallSelected();e.SuppressKeyPress=true;}};
            units.SelectedIndexChanged+=(s,e)=>RefreshDisplay();
            notation.SelectedIndexChanged+=(s,e)=>ApplyNotation();
            precision.SelectedIndexChanged+=(s,e)=>RefreshDisplay();
            operation.SelectionChangeCommitted+=(s,e)=>ShowScreen("calculate");
            operation.SelectedIndexChanged+=(s,e)=>RefreshDisplay();
            precision.Enabled=false;

            KeyButton("Ans",236,7,59,26,()=>Key("Ans"));
            KeyButton(";",301,7,58,26,()=>Key(";"));
            KeyButton("Режим",17,163,81,31,()=>ShowScreen("mode"));
            KeyButton("Настройки",104,163,82,31,()=>ShowScreen("settings"));
            KeyButton("История",192,163,80,31,()=>ShowScreen("history"));
            KeyButton("Дробь",278,163,81,31,ToggleFraction);
            shiftKey=(DeviceKey)KeyButton("SHIFT",17,200,58,34,()=>SetShift(!shifted));
            KeyButton("◀",82,200,49,34,()=>Caret(-1)); KeyButton("▶",138,200,49,34,()=>Caret(1));
            KeyButton("↑",194,200,49,34,()=>History(-1)); KeyButton("↓",250,200,49,34,()=>History(1));
            KeyButton("Копия",306,200,53,34,()=>{if(resultReady)try{Clipboard.SetText(result.Text);}catch(System.Runtime.InteropServices.ExternalException){}});
            string[] normal={"sin","cos","tan","ln","log","√","x²","xʸ","1/x","|x|","n!","π","MC","MR","M+","M−","STO","x"};
            string[] second={"asin","acos","atan","eˣ","10ˣ","∛","x³","ⁿ√","%","round","nCr","e","sinh","cosh","tanh","mod","nPr",";"};
            for(int i=0;i<normal.Length;i++) {
                string regular=normal[i],alt=second[i];
                var button=(DeviceKey)KeyButton(regular,17+i%6*58,239+i/6*32,52,29,()=>{
                    Key(shifted?alt:regular);if(shifted)SetShift(false);
                });
                alternate.Add(button,alt);button.PrimaryLabel=regular;button.AlternateLabel=alt;
            }
            string[,] keypad={{"7","8","9","⌫","AC"},{"4","5","6","×","÷"},{"1","2","3","+","−"},{"0",".","(",")","="}};
            for(int y=0;y<4;y++)for(int x=0;x<5;x++) {
                string label=keypad[y,x];
                var button=KeyButton(label,17+x*69,340+y*39,66,35,()=>Key(label));
                if(label=="=")AcceptButton=button;
            }
            input.KeyDown+=(s,e)=>{
                if(e.KeyCode==Keys.Enter){Calculate();e.SuppressKeyPress=true;}
                else if(e.KeyCode==Keys.Up||e.KeyCode==Keys.Down){History(e.KeyCode==Keys.Up?-1:1);e.SuppressKeyPress=true;}
                else if(e.KeyCode==Keys.Left||e.KeyCode==Keys.Right||e.KeyCode==Keys.Home||e.KeyCode==Keys.End){resultReady=false;}
            };
            input.TextChanged+=(s,e)=>{resultReady=false;};
            input.KeyPress+=(s,e)=>{
                if(!resultReady||Char.IsControl(e.KeyChar))return;
                if("+-*/^".IndexOf(e.KeyChar)>=0){e.Handled=true;Key(e.KeyChar.ToString());}
            };
            displayMenu.BringToFront();
            Shown+=(s,e)=>input.Focus();
            RefreshDisplay();
        }
        ComboBox MenuSelect(string label,int x,int y,int w,string[] values) {
            var combo=new ComboBox{Left=x,Top=y,Width=w,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName=label};
            combo.Items.AddRange(values);combo.SelectedIndex=0;displayMenu.Controls.Add(combo);return combo;
        }
        void ShowScreen(string next) {
            if(screen==next)next="calculate";
            screen=next;
            bool main=next=="calculate";
            displayMenu.Visible=!main;input.Visible=result.Visible=indicators.Visible=main;
            units.Visible=notation.Visible=precision.Visible=next=="settings";
            operation.Visible=modeHint.Visible=next=="mode";replay.Visible=next=="history";
            menuTitle.Text=next=="settings"?"Угол                  Формат числа":next=="mode"?"Режим вычисления":history.Count==0?"История пока пуста":"Enter или двойной щелчок → повторить";
            if(next=="history") {
                replay.Items.Clear();replay.Items.AddRange(history.AsEnumerable().Reverse().Cast<object>().ToArray());
                if(replay.Items.Count>0)replay.SelectedIndex=0;replay.Focus();
            } else if(next=="mode")operation.Focus();
            else if(next=="settings")units.Focus();
            else input.Focus();
            RefreshDisplay();
        }
        protected override bool ProcessCmdKey(ref Message message,Keys keyData) {
            if(keyData==Keys.Escape&&screen!="calculate"){ShowScreen("calculate");return true;}
            return base.ProcessCmdKey(ref message,keyData);
        }
        void RecallSelected() {if(replay.SelectedItem is Calculation)Recall((Calculation)replay.SelectedItem);}
        void Recall(Calculation entry) {
            if(screen!="calculate")ShowScreen("calculate");
            operation.SelectedIndex=entry.Mode;ans=entry.Value;
            input.Text=entry.Expression;input.SelectionStart=input.TextLength;
            resultReady=true;RefreshDisplay();input.Focus();
        }
        void RefreshDisplay() {
            modeHint.Text=new[]{"Обычные выражения, например 3 × (2 + 4).","Введите ряд чисел: 2;4;9","Введите ряд чисел: 2;4;9","Введите функцию и интервал: x²−4;0;3"}[operation.SelectedIndex];
            string mode=new[]{"ВЫЧИСЛЕНИЯ","СРЕДНЕЕ","ОТКЛОНЕНИЕ","КОРЕНЬ"}[operation.SelectedIndex];
            indicators.Text=(shifted?"SHIFT  ":"")+new[]{"DEG","RAD","GRAD"}[units.SelectedIndex]+"  "+mode+
                (memory!=0?"  M":"")+(fraction?"  a/b":"");
            if(resultReady)FormatResult();
        }
        void SetShift(bool enabled) {
            shifted=enabled;shiftKey.Text=enabled?"SHIFT •":"SHIFT";
            foreach(var key in alternate) {
                key.Key.Text=enabled?key.Value:key.Key.PrimaryLabel;
                key.Key.Invalidate();
            }
            RefreshDisplay();
        }
        void Caret(int direction) {
            if(screen!="calculate")ShowScreen("calculate");
            resultReady=false;
            input.SelectionStart=Math.Max(0,Math.Min(input.TextLength,input.SelectionStart+direction));
            input.SelectionLength=0;input.Focus();
        }
        void History(int direction) {
            if(history.Count==0)return;
            historyIndex=Math.Max(0,Math.Min(history.Count,historyIndex+direction));
            if(historyIndex<history.Count)Recall(history[historyIndex]);
            else {input.Clear();result.Clear();input.Focus();}
        }
        void ToggleFraction() {
            if(screen!="calculate")ShowScreen("calculate");
            fraction=!fraction;RefreshDisplay();
        }
        void ApplyNotation() {
            bool scientific=notation.SelectedIndex==2;
            precision.Enabled=notation.SelectedIndex==1||scientific;
            int index=Math.Max(0,precision.SelectedIndex);
            precision.BeginUpdate();
            precision.Items.Clear();
            precision.Items.AddRange(Enumerable.Range(scientific?1:0,10).Select(i=>i+(scientific?" знач. цифр":" знаков")).ToArray());
            precision.SelectedIndex=index;
            precision.EndUpdate();
            RefreshDisplay();
        }
        void FormatResult() {
            if(fraction&&Math.Abs(ans)<1e9) {
                var value=Math.Abs(ans);
                for(int denominator=1;denominator<=9999;denominator++) {
                    double numerator=Math.Round(value*denominator);
                    if(Math.Abs(numerator/denominator-value)>1e-13*Math.Max(1,value))continue;
                    if(denominator>1&&numerator!=0) {
                        result.Text=(ans<0?"−":"")+numerator.ToString("0",Numbers)+"/"+denominator.ToString(Numbers);
                        return;
                    }
                    break;
                }
            }
            int digits=Math.Max(0,precision.SelectedIndex);
            switch(notation.SelectedIndex) {
                case 1:result.Text=ans.ToString("F"+digits,Numbers);break;
                case 2:result.Text=ans.ToString("E"+Math.Max(0,digits),Numbers);break;
                case 3:
                    int exp=ans==0?0:3*(int)Math.Floor(Math.Log10(Math.Abs(ans))/3);
                    exp=Math.Max(-321,exp);
                    result.Text=(ans/Math.Pow(10,exp)).ToString("G10",Numbers)+" ×10^"+exp;break;
                default:result.Text=ans.ToString("G12",Numbers);break;
            }
        }
        void Place(Control c,int x,int y,int w,int h) {
            c.Bounds=new Rectangle(x,y,w,h);body.Controls.Add(c);
        }
        Button KeyButton(string label,int x,int y,int w,int h,Action action) {
            var button=new DeviceKey(label);
            button.Click+=(s,e)=>action();Place(button,x,y,w,h);return button;
        }
        sealed class DeviceKey : Button {
            bool hover,pressed;
            public string PrimaryLabel,AlternateLabel;
            public DeviceKey(string label) {
                Text=label;AccessibleName=label;Cursor=Cursors.Hand;
                SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor,true);
                BackColor=Color.Transparent;
            }
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=pressed=false;Invalidate();}
            protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);pressed=true;Invalidate();}
            protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);pressed=false;Invalidate();}
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;Art.Prepare(g);
                bool number=Text.Length==1&&Char.IsDigit(Text[0]),accent=Text=="=",clear=Text=="AC";
                var r=new RectangleF(1,pressed?3:1,Width-2,Height-6);
                Art.Round(g,new RectangleF(1,4,Width-2,Height-5),9,Art.C("#111721"));
                var top=accent?Art.C("#D6E2B4"):clear?Art.C("#E6C2AA"):number?Art.C("#F5F4EE"):Art.C("#474843");
                if(hover)top=ControlPaint.Light(top,.18f);
                Art.Round(g,r,6,top,Focused?Art.C("#D6E2B4"):(Color?)null);
                bool secondary=!String.IsNullOrEmpty(AlternateLabel)&&Text!=AlternateLabel;
                if(secondary) Art.Label(g,AlternateLabel,4,2,Width-8,9,8,Art.C("#E2D3A9"),false,StringAlignment.Far);
                Art.Label(g,Text,0,r.Y+(secondary?5:0),Width,r.Height-(secondary?5:0),number?17:12,
                    number||accent||clear?Art.C("#22221F"):Art.White,true,StringAlignment.Center);
            }
        }
        void Key(string key) {
            if(screen!="calculate")ShowScreen("calculate");
            if(resultReady&&key.Length==1&&"0123456789.(".Contains(key))input.Clear();
            else if(resultReady&&key.Length==1&&"+−×÷-*/^".Contains(key)) {
                input.Text="Ans";input.SelectionStart=input.TextLength;
            }
            else if(resultReady&&(key=="x²"||key=="x³"||key=="n!")) {
                input.Text="Ans";input.SelectionStart=input.TextLength;
            }
            switch(key) {
                case "=":Calculate();return;
                case "AC":input.Clear();resultReady=false;result.Text="0";input.Focus();return;
                case ")":
                    if(input.SelectionLength==0&&input.SelectionStart<input.TextLength&&input.Text[input.SelectionStart]==')') {
                        input.SelectionStart++;input.Focus();return;
                    }
                    break;
                case "MC":memory=0;RefreshDisplay();return;
                case "STO":variable=ans;return;
                case "MR":key=memory.ToString("G15",CultureInfo.InvariantCulture);break;
                case "M+":memory+=ans;RefreshDisplay();return;
                case "M−":memory-=ans;RefreshDisplay();return;
                case "⌫":
                    if(input.SelectionLength>0)input.SelectedText="";
                    else if(input.SelectionStart>0){input.SelectionStart--;input.SelectionLength=1;input.SelectedText="";}
                    input.Focus();return;
                case "sin":case "cos":case "tan":case "asin":case "acos":case "atan":case "ln":case "log":case "sinh":case "cosh":case "tanh":
                case "round":case "nCr":case "nPr":case "mod":key+="(";break;
                case "eˣ":key="exp(";break;
                case "10ˣ":key="10^(";break;
                case "x²":key="^2";break;
                case "x³":key="^3";break;
                case "1/x":key="1/(";break;
                case "|x|":key="abs(";break;
                case "%":key="pct(";break;
                case "∛":key="cbrt(";break;
                case "ⁿ√":key="root(";break;
                case "√":key="sqrt(";break;
                case "xʸ":if(resultReady){input.Text="Ans";input.SelectionStart=input.TextLength;}key="^";break;
                case "n!":key="!";break;
            }
            if(key.EndsWith("(",StringComparison.Ordinal)) {
                if(resultReady)input.Clear();
                int start=input.SelectionStart;
                string selected=input.SelectedText;
                input.SelectedText=key+selected+")";
                input.SelectionStart=start+key.Length+selected.Length;
            } else input.SelectedText=key;
            input.Focus();
        }
        Func<double,double> Compile(string expression) {
            return Formula.Compile(expression,ans:ans,angleFactor:new[]{Math.PI/180,1,Math.PI/200}[units.SelectedIndex]);
        }
        double Evaluate(string expression) {return Compile(expression)(variable);}
        double Solve(string[] args) {
            if(args.Length!=3)throw new FormatException("Формат: f(x); a; b");
            var f=Compile(args[0]);
            double a=Evaluate(args[1]),b=Evaluate(args[2]),fa=f(a),fb=f(b);
            if(fa==0)return a;if(fb==0)return b;
            if(!(a<b)||!Finite(fa)||!Finite(fb)||Math.Sign(fa)==Math.Sign(fb))
                throw new FormatException("Нужен интервал со сменой знака");
            for(int i=0;i<70;i++) {
                double x=a/2+b/2,fx=f(x);
                if(!Finite(fx))throw new FormatException("Разрыв функции");
                if(Math.Abs(fx)<1e-11)return x;
                if(Math.Sign(fx)==Math.Sign(fa))a=x;else b=x;
            }
            throw new FormatException("Корень не найден");
        }
        static bool Finite(double value) {return !Double.IsNaN(value)&&!Double.IsInfinity(value);}
        void Calculate() {
            if(screen=="history"){RecallSelected();return;}
            if(screen!="calculate"){ShowScreen("calculate");return;}
            try {
                double value;
                if(operation.SelectedIndex==0)value=Evaluate(input.Text);
                else if(operation.SelectedIndex==3)value=Solve(input.Text.Split(';'));
                else {
                    var items=input.Text.Split(';').Select(Evaluate).ToArray();
                    var mean=items.Average();
                    value=operation.SelectedIndex==1?mean:Math.Sqrt(items.Average(v=>(v-mean)*(v-mean)));
                }
                if(!Finite(value))throw new FormatException("Вне области определения");
                ans=value;resultReady=true;FormatResult();
                var entry=new Calculation{Expression=input.Text,Result=result.Text,Mode=operation.SelectedIndex,Value=value};
                if(history.Count==0||history[history.Count-1].ToString()!=entry.ToString()||history[history.Count-1].Mode!=entry.Mode) {
                    if(history.Count>=50)history.RemoveAt(0);
                    history.Add(entry);
                }
                historyIndex=history.Count;
                input.SelectAll();
            } catch(FormatException ex) {resultReady=false;result.Text=ex.Message;input.SelectionStart=input.TextLength;}
            input.Focus();
        }
    }
}
