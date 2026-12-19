using UnityEngine;
using GlobalFire.Economy;
using GlobalFire.Net;
using GlobalFire.Presentation;

namespace GlobalFire.UI
{
    public class HudRenderer : MonoBehaviour
    {
        public GameWorld World;
        public HudModel Model = new();
        public Rect TrainRect => layout.Train;
        public Rect MapRect => layout.Map;
        public struct Layout
        {
            public Rect Map, Train, Info, Orders, Top;
            public Layout(float w,float h)
            {
                float map=Mathf.Clamp(h*.223f,136,212);
                Map=new Rect(21,h-21-map,map,map);
                float button=Mathf.Clamp(w*.091f,86,148);
                Orders=new Rect(w-58-3*button,h-132,3*button+44,118);
                Train=new Rect(Orders.x+14,h-96,button,68);
                Info=new Rect(Map.xMax+20,h-114,Mathf.Min(410,Orders.x-Map.xMax-32),100);
                Top=new Rect(14,12,w-28,48);
            }
        }
        Layout layout;
        readonly string[] types={"rifle","tank","sniper"};
        readonly string[] codes={"01   INF","02   ARM","03   REC"};
        static readonly Color Ink=new Color32(17,30,37,246), Slate=new Color32(37,54,61,255),
            Rule=new Color32(86,106,107,255), Cream=new Color32(244,242,215,255),
            Dim=new Color32(167,187,187,255), Gold=new Color32(255,196,81,255),
            Blue=new Color32(85,191,255,255), Red=new Color32(255,113,84,255);
        GUIStyle label;
        Camera cam;
        RtsCamera rig;
        readonly Vector2[] corners = new Vector2[4];
        PresentationFrame f;
        void OnEnable() { BattleView.OverHud=Over; }
        void OnDisable() { if(BattleView.OverHud==Over) BattleView.OverHud=null; }
        void Start() { cam=Camera.main; if(cam) rig=cam.GetComponent<RtsCamera>(); }
        void LateUpdate()
        {
            layout=new Layout(Screen.width,Screen.height);
            f=BattleView.Frame;
            if(f!=null) Model.Apply(f);
        }
        bool Over(Vector2 screen)
        {
            var p=new Vector2(screen.x,Screen.height-screen.y);
            return Model.IsOver || layout.Top.Contains(p) || layout.Info.Contains(p) || layout.Orders.Contains(p) || layout.Map.Contains(p);
        }
        static void Box(Rect r, Color c)
        {
            GUI.color=c; GUI.DrawTexture(r,Texture2D.whiteTexture); GUI.color=Color.white;
        }
        static void Panel(Rect r,Color accent)
        {
            Box(new Rect(r.x+3,r.y+4,r.width,r.height),new Color(0,0,0,.23f));
            Box(r,Rule); Box(new Rect(r.x+1,r.y+1,r.width-2,r.height-2),Ink);
            Box(new Rect(r.x,r.y,36,3),accent);
        }
        void Text(float x,float y,float w,string text,Color color,int size=14,bool bold=false,bool center=false)
        {
            label.fontSize=size; label.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
            label.alignment=center?TextAnchor.MiddleCenter:TextAnchor.MiddleLeft;
            label.normal.textColor=color;
            GUI.Label(new Rect(x,y,w,size+10),text,label);
        }
        static void Line(Vector2 a, Vector2 b, Color c)
        {
            var old=GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(b.y-a.y,b.x-a.x)*Mathf.Rad2Deg,a);
            Box(new Rect(a.x,a.y,Vector2.Distance(a,b),1.5f),c);
            GUI.matrix=old;
        }
        void OnGUI()
        {
            if (World==null || f==null || Screen.width<600) return;
            label ??= new GUIStyle(GUI.skin.label){wordWrap=false,clipping=TextClipping.Clip,padding=new RectOffset()};
            GUI.depth=-20;
            var top=layout.Top;
            Panel(top,Gold);
            float w=top.width;
            Text(30,22,124,"全球烽火",Gold,19,true);
            Text(14+w*.127f,24,w*.143f,$"资源  {Model.Resources}",Cream,16,true);
            Text(14+w*.27f,24,w*.143f,$"战术点  {Model.TacticalPoints}",Gold,15);
            Text(14+w*.405f,24,w*.117f,$"兵力  {Model.AliveUnits}",Cream,15);
            Text(14+w*.52f,24,w*.132f,$"信标  {Model.BeaconsOwned} / {Model.BeaconsTotal}",Dim,15);
            float sx=14+w*.65f;
            Text(sx,18,w*.225f,$"得分  {Model.Score}  /  {f.WinScore:0}",Cream,14,true);
            Box(new Rect(sx,45,w*.21f,4),Slate);
            Box(new Rect(sx,45,w*.21f*Mathf.Clamp01(f.Score/Mathf.Max(f.WinScore,1)),4),Gold);
            Text(top.xMax-92,22,86,Model.TimeText,Cream,18,true,true);
            DrawMap(); DrawInfo(); DrawOrders();
            if(f.IsOver) DrawResult();
        }
        static Vector2 Pixel(Rect r,Vector2 p) => new Vector2(r.center.x+p.x*r.width/(2*MapBuilder.Half),r.center.y-p.y*r.height/(2*MapBuilder.Half));
        public static Vector2 MapWorld(Rect r,Vector2 p) => new Vector2((p.x-r.center.x)*2*MapBuilder.Half/r.width,(r.center.y-p.y)*2*MapBuilder.Half/r.height);
        void DrawMap()
        {
            var r=MapRect;
            Panel(new Rect(r.x-7,r.y-7,r.width+14,r.height+14),Gold);
            Box(r,new Color32(56,76,66,255));
            for(int i=1;i<8;i++) {
                Box(new Rect(r.x+r.width*i/8,r.y,1,r.height),Rule);
                Box(new Rect(r.x,r.y+r.height*i/8,r.width,1),Rule);
            }
            for(int i=0;i<f.Points.Count;i++) {
                var point=f.Points[i]; var v=Pixel(r,point.Position);
                float size=point.Kind==StructureKind.Expansion?3:6;
                Box(new Rect(v.x-size/2,v.y-size/2,size,size),point.OwnerId==0?Blue:point.OwnerId==1?Red:Gold);
            }
            for(int i=0;i<f.Units.Count;i++) {
                var u=f.Units[i]; var v=Pixel(r,u.Position); float s=u.IsBuilding?7:3;
                Box(new Rect(v.x-s/2,v.y-s/2,s,s),u.OwnerId==0?Blue:Red);
            }
            if(cam) {
                for(int i=0;i<4;i++) {
                    var ray=cam.ViewportPointToRay(new Vector3(i==1||i==2?1:0,i>=2?1:0));
                    if(new Plane(Vector3.up,Vector3.zero).Raycast(ray,out float distance)) {
                        var hit=ray.GetPoint(distance); var v=Pixel(r,new Vector2(hit.x,hit.z));
                        corners[i]=new Vector2(Mathf.Clamp(v.x,r.x,r.xMax),Mathf.Clamp(v.y,r.y,r.yMax));
                    }
                }
                for(int i=0;i<4;i++) Line(corners[i],corners[(i+1)%4],Cream);
            }
            if(!f.IsOver && rig && Event.current.type==EventType.MouseDown && Event.current.button==0 && r.Contains(Event.current.mousePosition)) {
                rig.Focus(MapWorld(r,Event.current.mousePosition)); Event.current.Use(); Debug.Log("VISUAL_ACTION kind=map");
            }
        }
        void DrawInfo()
        {
            var r=layout.Info; float x=r.x+16,y=r.y;
            Color team=f.PlayerId==0?Blue:Red;
            Panel(r,team);
            string title=f.PlayerId==0?"蓝方指挥部":"红方指挥部";
            string hint="左键选兵   /   右键移动   /   滚轮缩放";
            for(int i=0;i<f.Units.Count;i++) {
                var u=f.Units[i]; if(u.Id!=BattleView.SelectedId) continue;
                title=World.Data.Unit(u.DefId).name+"   #"+u.Id;
                hint=$"生命  {u.Hp:0} / {u.MaxHp:0}     右键下达移动指令";
                break;
            }
            Text(x,y+8,r.width-32,title,Cream,18,true);
            Text(x,y+40,r.width-32,hint,Dim,13);
            Text(x,y+67,r.width-32,"WASD 平移    HOME 基地    SPACE 全图",team,12,true);
        }
        void DrawOrders()
        {
            var r=layout.Orders;
            Panel(r,Gold);
            Text(r.x+14,r.y+7,r.width-28,"部队生产    /    REINFORCEMENTS",Gold,13,true);
            for(int i=0;i<3;i++) {
                var b=TrainRect; b.x+=i*(b.width+8);
                var d=World.Data.Unit(types[i]); bool enabled=!f.IsOver && f.Resources>=d.cost;
                bool hover=enabled && b.Contains(Event.current.mousePosition);
                Box(b,hover?Rule:Slate); Box(new Rect(b.x,b.yMax-3,b.width,3),enabled?Gold:Rule);
                Text(b.x,b.y+1,b.width,codes[i],Dim,10,true,true);
                Text(b.x,b.y+19,b.width,d.name,enabled?Cream:Dim,15,true,true);
                Text(b.x,b.y+41,b.width,d.cost.ToString(),enabled?Gold:Dim,13,true,true);
                if(enabled && GUI.Button(b,GUIContent.none,GUIStyle.none)) {
                    var p=MapBuilder.PlayerSpawn(f.PlayerId);
                    BattleView.Submit?.Invoke(new PlayerCommand{Kind=CommandKind.Train,PlayerId=f.PlayerId,StrA=types[i],X=p.x,Y=p.y});
                }
            }
        }
        public static string Result(int winner,int local)=>winner<0?"平局":winner==local?"胜利":"失败";
        void DrawResult()
        {
            Box(new Rect(0,0,Screen.width,Screen.height),new Color(0,0,0,.38f));
            var r=new Rect(Screen.width/2-220,Screen.height/2-111,440,222);
            Panel(r,Gold);
            Text(r.x,r.y+17,r.width,"战  斗  简  报      /      AFTER ACTION",Gold,14,true,true);
            Text(r.x,r.y+49,r.width,Result(f.WinnerId,f.PlayerId),Cream,40,true,true);
            string reason=f.EndReason switch {"beacon_score"=>"信标积分达标","time_limit"=>"对局时间结束","hq_destroyed"=>"主基地被摧毁",_=>"战斗结束"};
            Text(r.x,r.y+111,r.width,reason+"     ·     "+Model.TimeText,Dim,15,false,true);
            Box(new Rect(r.x+44,r.y+151,r.width-88,1),Rule);
            Text(r.x,r.y+166,r.width,$"我方  {f.Score:0}      :      {f.EnemyScore:0}  敌方",Cream,20,true,true);
        }
    }
}
