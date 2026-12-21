using Core;
using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UIElements;
using static TUIStyle;

[System.ComponentModel.DisplayName("框架实验室")]
[System.ComponentModel.Description("编辑航道，对比两种寻路算法。用事件和定时器驱动航行，再用二进制快照还原地图。")]
public sealed class FrameworkLabScene : Scene
{
    internal sealed class Pulse { }
    internal sealed class Snapshot { public byte[] bytes; }
    internal bool running;
    internal int signals;
    TUILaboratory view;

    public override void OnEnter() => view = Game.UI.Open<TUILaboratory>();

    [Timer(0.12f, -1)]
    void Tick()
    {
        if (running) Game.Event.RunEvent(new Pulse());
    }

    [Event]
    void Advance(Pulse pulse)
    {
        signals++;
        view?.Step();
    }
}

[UIConfig(0, HideIfOpenOtherUI = false)]
internal sealed class TUILaboratory : TUI
{
    const int W = 17, H = 11, Start = W * 5 + 1;
    readonly byte[] grid = new byte[W * H];
    readonly Button[] tiles = new Button[W * H];
    readonly List<int> route = new();
    readonly int[] visited = new int[W * H];
    readonly Button[] tabs = new Button[5];
    sealed class Beacon : SObject { }
    sealed class LightSignal : SComponent { public int Cell { get; set; } }
    Beacon beacon;
    Image coast;
    readonly Color sea = new Color32(23, 56, 65, 255), reef = new Color32(84, 108, 112, 255),
        wake = new Color32(57, 217, 183, 255), search = new Color32(32, 106, 123, 255);
    FrameworkLabScene scene;
    VisualElement panel;
    Label stats, note;
    Button play;
    int goal, cursor, explored, tab;
    bool movingGoal, breadth;

    protected override void Binding()
    {
        scene = (FrameworkLabScene)Game.Scene;
        ui.style.backgroundColor = (Color)new Color32(6, 20, 29, 255);
        coast=new Image { scaleMode=ScaleMode.ScaleAndCrop, pickingMode=PickingMode.Ignore };
        coast.StretchToParentSize();
        coast.style.opacity=.55f;
        ui.Add(coast);
        var card = Card(ui, 1040, 644);
        Text(card,"潮汐航线",32,20,230,50,34,Paper);
        Text(card,"框架实验室    /    FRAMEWORK LAB",234,28,450,40,16,Mint);
        Block(card,902,24,108,40,Color.clear).name = "AtlasBackSlot";
        Block(card,32,82,976,1,Field);
        string[] names = { "01  寻路", "02  事件", "03  存档", "04  组件", "05  资源" };
        for (int i=0;i<tabs.Length;i++)
        {
            int id=i;
            tabs[i]=ActionButton(card,names[i],32+i*130,101,122,42,()=>Select(id));
            tabs[i].RegisterCallback<PointerLeaveEvent>(_=>PaintTabs());
        }
        for (int i=0;i<tiles.Length;i++)
        {
            int index=i;
            var tile=new Button(()=>Edit(index));
            Place(tile,32+i%W*38,164+i/W*38,35,35);
            var s=tile.style;
            s.borderTopWidth=s.borderBottomWidth=s.borderLeftWidth=s.borderRightWidth=0;
            s.borderTopLeftRadius=s.borderBottomLeftRadius=s.borderTopRightRadius=s.borderBottomRightRadius=6;
            s.color=Ink;
            s.fontSize=16;
            tile.RegisterCallback<PointerEnterEvent>(_=>s.opacity=.68f);
            tile.RegisterCallback<PointerLeaveEvent>(_=>s.opacity=1);
            card.Add(tile);
            tiles[i]=tile;
        }
        string[] key={"暗礁","已探索","航线","航船","终点"};
        Color[] colors={reef,search,wake,Paper,Gold};
        for(int i=0;i<key.Length;i++)
        {
            Block(card,34+i*128,603,13,13,colors[i]);
            Text(card,key[i],56+i*128,592,92,34,15,Mint);
        }
        panel=Block(card,702,102,306,518,new Color32(15,46,52,255));
        panel.pickingMode=PickingMode.Position;
        ResetMap();
        Select(0);
    }

    void PaintTabs()
    {
        for(int i=0;i<tabs.Length;i++)
        {
            tabs[i].style.backgroundColor=i==tab ? Gold : Field;
            tabs[i].style.color=i==tab ? Ink : Paper;
        }
    }

    void Select(int id)
    {
        tab=id;
        PaintTabs();
        panel.Clear();
        play=null;
        string[] titles={"A*  /  广度搜索","Timer  /  Event","Data  /  DBuffer","SObject  /  组件","SLoader  /  资源"};
        string[] help={
            "点击格子增减暗礁。切换算法，比较同一条航线需要探索的格数。",
            "定时器每 0.12 秒派发一次事件。也可以单步触发，观察事件计数与船的位置。",
            "把地图、终点、进度和算法写入场景数据。修改地图后读取快照，离开场景会清除。",
            "创建航标对象，再装配信号灯。点击格子移动灯位，在 WorldGraph 中观察对象和组件。",
            "通过场景加载器载入登录页的海岸图。释放后背景消失，其他持有者仍可使用资源。"};
        Text(panel,titles[id],20,16,270,42,23,Paper);
        Text(panel,help[id],20,62,266,94,16,Mint).style.whiteSpace=WhiteSpace.Normal;
        stats=Text(panel,"",20,162,266,94,18,Gold);
        note=Text(panel,"",20,425,266,82,15,Mint);
        note.style.whiteSpace=WhiteSpace.Normal;
        Button Control(string label,int row,Action click,bool primary=false) =>
            ActionButton(panel,label,20,270+row*51,266,42,click,primary);
        if(id==0)
        {
            Control(breadth?"改用 A*":"改用广度搜索",0,()=>{breadth=!breadth;Plan();Select(0);},true);
            Control(movingGoal?"模式 · 放置终点":"模式 · 编辑暗礁",1,()=>{movingGoal=!movingGoal;Select(0);});
            Control("恢复初始地图",2,()=>{ResetMap();Select(0);});
            note.text=movingGoal?"点击通行格设置终点。":"点击模式按钮可改为移动终点。";
        }
        else if(id==1)
        {
            play=Control("",0,()=>{scene.running=!scene.running;Draw();},true);
            Control("派发一次事件",1,()=>{scene.running=false;Game.Event.RunEvent(new FrameworkLabScene.Pulse());});
            Control("回到起点",2,()=>{scene.running=false;cursor=0;Draw();});
            note.text="Game.Event.RunEvent → Advance → Step";
        }
        else if(id==2)
        {
            Control("写入快照",0,Save,true);
            Control("读取快照",1,Restore);
            Control("清除快照",2,()=>{scene.Data.Remove<FrameworkLabScene.Snapshot>();note.text="已清除";Draw();});
            note.text="快照只保存在当前 Scene.Data 中。";
        }
        else if(id==3)
        {
            Control("创建航标",0,()=>
            {
                if(beacon==null) scene.AddChild(beacon=new Beacon());
                Draw();
            },true);
            Control("装配 / 卸下信号灯",1,()=>
            {
                if(beacon==null){note.text="请先创建航标。";return;}
                if(!beacon.RemoveComponent<LightSignal>())
                    beacon.AddComponent<LightSignal>().Cell=goal;
                note.text="点击格子可移动已装配的信号灯。";
                Draw();
            });
            Control("销毁航标",2,()=>{beacon?.Dispose();beacon=null;Draw();});
            note.text="Scene → Beacon → LightSignal";
        }
        else
        {
            Control("加载海岸图",0,()=>
            {
                if(coast.image!=null) return;
                try
                {
                    coast.image=scene.Loader.Load<Texture2D>(AssetAddresses.Res.Module.FGUI_AtlasCoast);
                    note.text="已通过场景 Loader 持有纹理。";
                }
                catch(Exception e){note.text=e.Message;}
                Draw();
            },true);
            Control("释放纹理",1,()=>
            {
                var texture=coast.image;
                coast.image=null;
                if(texture!=null) scene.Loader.Release(texture);
                note.text="已释放当前场景对纹理的引用。";
                Draw();
            });
            note.text="Module_FGUI_AtlasCoast";
        }
        Draw();
    }

    void ResetMap()
    {
        goal=W*5+15;
        for(int i=0;i<grid.Length;i++)
        {
            int x=i%W,y=i/W;
            grid[i]=(byte)(((x==4 || x==12) && y>2 || x==8 && y<8) ? 0 : 1);
        }
        Plan();
    }

    void Edit(int index)
    {
        if(tab==3)
        {
            if(beacon!=null && beacon.TryGetComponent<LightSignal>(out var light))
            {
                light.Cell=index;
                Draw();
            }
            else note.text="先创建航标并装配信号灯。";
            return;
        }
        if(index==Start) return;
        if(tab==0 && movingGoal)
        {
            if(grid[index]==0) return;
            goal=index;
        }
        else if(index!=goal) grid[index]^=1;
        Plan();
        Draw();
    }

    void Plan()
    {
        scene.running=false;
        cursor=0;
        route.Clear();
        Array.Clear(visited,0,visited.Length);
        if(breadth)
        {
            Flood();
            return;
        }
        var map=new AStarData(W,H,grid,float3.zero,new float3(1,0,1));
        var finder=new AStarFinder();
        try
        {
            finder.Init(map);
            bool ok=finder.Finding(new int2(Start%W,Start/W),new int2(goal%W,goal/W),
                algorithm:PathFindingMethod.AStar);
            explored=finder.ExploredCount;
            for(int i=0;i<explored;i++)
            {
                var xy=finder.GetExploredNode(i).xy;
                visited[xy.y*W+xy.x]=1;
            }
            if(!ok) return;
            var path=new FastList<int2>();
            finder.GetGrids(path);
            for(int i=0;i<path.Count;i++) route.Add(path[i].y*W+path[i].x);
        }
        finally { finder.Dispose();map.Dispose(); }
    }

    // AStarFinder 的 Breadth 分支只返回可达性。用四邻域队列保留对照组的前驱和搜索范围。
    void Flood()
    {
        var queue=new Queue<int>();
        var parent=new int[grid.Length];
        visited[Start]=1;
        queue.Enqueue(Start);
        explored=1;
        while(queue.Count>0)
        {
            int at=queue.Dequeue();
            if(at==goal)
            {
                for(int i=goal;i!=Start;i=parent[i]) route.Add(i);
                route.Add(Start);
                route.Reverse();
                return;
            }
            void Visit(int next)
            {
                if(grid[next]==0 || visited[next]!=0) return;
                visited[next]=1;
                parent[next]=at;
                explored++;
                queue.Enqueue(next);
            }
            if(at%W>0) Visit(at-1);
            if(at%W<W-1) Visit(at+1);
            if(at>=W) Visit(at-W);
            if(at<grid.Length-W) Visit(at+W);
        }
    }

    internal void Step()
    {
        if(cursor+1<route.Count) cursor++;
        if(cursor+1>=route.Count) scene.running=false;
        Draw();
    }

    void Draw()
    {
        for(int i=0;i<grid.Length;i++)
        {
            tiles[i].text="";
            tiles[i].style.backgroundColor=grid[i]==0?reef:visited[i]!=0?search:sea;
        }
        for(int i=0;i<route.Count;i++) tiles[route[i]].style.backgroundColor=i<cursor?Mint:wake;
        tiles[goal].style.backgroundColor=Gold;
        tiles[goal].text="B";
        int ship=route.Count>0?route[cursor]:Start;
        tiles[ship].style.backgroundColor=Paper;
        tiles[ship].text="A";
        bool saved=scene.Data.TryGet<FrameworkLabScene.Snapshot>(out var snap);
        stats.text=(breadth?"广度搜索":"A*")+"    ·    探索 "+explored+" 格\n"+
            (route.Count==0?"航线被阻断":cursor==route.Count-1?"已抵达终点":$"航程   {cursor} / {route.Count-1}")+"\n"+
            (tab==2 ? saved?$"快照   {snap.bytes.Length} B":"尚无快照" : $"事件   {scene.signals} 次");
        if(beacon!=null && beacon.TryGetComponent<LightSignal>(out var signal))
        {
            tiles[signal.Cell].style.backgroundColor=(Color)new Color32(255,147,107,255);
            tiles[signal.Cell].text="!";
        }
        if(tab==3) stats.text=beacon==null?"尚无航标":$"GID   {beacon.gid}\n信号灯   "+(beacon.HasComponent<LightSignal>()?"已装配":"未装配");
        if(tab==4) stats.text=coast.image==null?"暂无纹理引用":$"{coast.image.name}\n{coast.image.width} × {coast.image.height} px";
        if(play!=null)
        {
            play.text=scene.running?"暂停航行":"自动航行";
            play.SetEnabled(cursor+1<route.Count);
        }
    }

    void Save()
    {
        using var b=new DBuffer(256);
        b.Write(goal);b.Write(cursor);b.Write(breadth);
        foreach(byte value in grid) b.Write(value);
        var bytes=b.ToBytes();
        scene.Data.Add(new FrameworkLabScene.Snapshot { bytes=bytes });
        note.text="已写入   "+BitConverter.ToString(bytes,0,8)+" …";
        Draw();
    }

    void Restore()
    {
        if(!scene.Data.TryGet<FrameworkLabScene.Snapshot>(out var snapshot)){note.text="请先写入快照。";return;}
        using var b=new DBuffer(snapshot.bytes);
        goal=b.Readint();
        int position=b.Readint();
        breadth=b.Readbool();
        for(int i=0;i<grid.Length;i++) grid[i]=b.Readbyte();
        Plan();
        cursor=Math.Min(position,Math.Max(0,route.Count-1));
        note.text="已还原地图和航程。";
        Draw();
    }
}
