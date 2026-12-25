using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.InputSystem;
using StickFight;
using static StickFight.Duel;
using static TUIStyle;

[System.ComponentModel.DisplayName("火柴人 · 断影")]
[System.ComponentModel.Description("天台一对一，连战三人。J 连拳、K 重踢，红光亮起时用空格闪身反击。")]
public sealed class StickFightScene : Scene
{
    public override void OnEnter() => Game.UI.Open<TUIStickFight>();
}

[UIConfig(0, HideIfOpenOtherUI = false)]
internal sealed class TUIStickFight : TUI
{
    readonly Duel duel = new();
    readonly Color cyan = new Color32(75,249,242,255), red = new Color32(255,84,88,255);
    Arena arena;
    VisualElement stage, hp, foe, dash;
    Label wave, combo, result, hint, damage;
    AudioSource sound;
    AudioClip swing, punch, kick, slip;
    float hitAt=-10, hitX, hold;
    bool left, right;
    int frame = -1;

    protected override void Binding()
    {
        ui.style.backgroundColor = (Color)new Color32(19,16,32,255);
        stage = new VisualElement();
        Place(stage,0,0,1280,720);
        ui.Add(stage);
        void Resize()
        {
            var bounds=ui.contentRect;
            if (bounds.width<=0 || bounds.height<=0) return;
            float scale=Mathf.Min(bounds.width/1280,bounds.height/720);
            stage.style.left=(bounds.width-1280)/2;
            stage.style.top=(bounds.height-720)/2;
            stage.style.scale=new Scale(new Vector3(scale,scale,1));
        }
        ui.RegisterCallback<GeometryChangedEvent>(_=>Resize());
        Resize();
        arena=new Arena(duel);
        arena.StretchToParentSize();
        stage.Add(arena);
        Label Title(string s,float x,float y,float w,int size,Color color,TextAnchor align=TextAnchor.MiddleCenter)
        {
            var label=Text(stage,s,x,y,w,64,size,color,align);
            label.style.unityFontStyleAndWeight=FontStyle.Bold;
            return label;
        }
        Title("01   /   断影",80,10,310,23,cyan,TextAnchor.MiddleLeft);
        Title("挑战者   /   CPU",820,10,300,23,red,TextAnchor.MiddleRight);
        wave=Title("",540,34,200,22,Paper);
        Block(stage,80,72,449,18,Ink);
        Block(stage,751,72,449,18,Ink);
        hp=Block(stage,83,75,443,12,cyan);
        foe=Block(stage,754,75,443,12,red);
        dash=Block(stage,80,101,141,5,cyan);
        combo=Title("",80,121,420,34,Paper,TextAnchor.MiddleLeft);
        result=Title("",290,203,700,54,Ink);
        hint=Title("",290,263,700,21,Ink);
        damage=Title("",0,0,82,28,Paper);
        damage.style.height=40;
        Pad("A   ←",54,110,b=>left=b);
        Pad("D   →",174,110,b=>right=b);
        Pad("空格   闪身",727,167,b=>{if(b) duel.Queue(Move.Dash);});
        Pad("J   连拳",907,148,b=>{if(b) duel.Queue(Move.Jab);});
        Pad("K   重踢",1068,148,b=>{if(b) duel.Queue(Move.Kick);});
        Title("断  影    /    ROOFTOP",300,609,405,20,Paper);
        stage.RegisterCallback<PointerDownEvent>(_=>{if(duel.Ended && duel.delay<=0) Restart();},TrickleDown.TrickleDown);
        duel.impact=(a,n)=>{
            arena.Burst(a);
            Play(a.Heavy?kick:punch);
            hitAt=duel.clock;
            hitX=(a==duel.player?duel.enemy:duel.player).x;
            damage.text="−"+n;
            damage.style.backgroundColor=Ink;
            damage.style.color=a==duel.player?cyan:red;
        };
        duel.swing=a=>Play(swing);
        duel.evade=()=>Play(slip);
        if(PlayerPrefs.GetInt("Login.Muted")==0)
        {
            sound=new GameObject("Duel impacts").AddComponent<AudioSource>();
            sound.spatialBlend=0;
            swing=Effect(.125f,0,1);
            punch=Effect(.17f,119,.61f);
            kick=Effect(.31f,88,.83f);
            slip=Effect(.23f,430,.2f);
        }
        stage.RegisterCallback<DetachFromPanelEvent>(_=>{
            if(sound) Object.Destroy(sound.gameObject);
            foreach(var clip in new[]{swing,punch,kick,slip}) if(clip) Object.Destroy(clip);
        });
        stage.schedule.Execute(UpdateFight).Every(1);
    }

    void Play(AudioClip clip)
    {
        if(sound && clip) sound.PlayOneShot(clip,.8f);
    }

    static AudioClip Effect(float seconds,float pitch,float noise)
    {
        const int rate=44100;
        float[] data=new float[(int)(seconds*rate)];
        var rng=new System.Random(173);
        float phase=0, filtered=0;
        for(int i=0;i<data.Length;i++)
        {
            float t=(float)i/data.Length;
            phase+=Mathf.PI*2*pitch*(.55f+2*Mathf.Exp(-14*t))/rate;
            filtered=Mathf.Lerp(filtered,(float)rng.NextDouble()*2-1,pitch==0?.11f:.52f);
            float env=pitch==0?Mathf.Sin(t*Mathf.PI):Mathf.Exp(-5*t);
            data[i]=Mathf.Clamp((Mathf.Sin(phase)*.8f+filtered*noise)*env,-1,1);
        }
        var clip=AudioClip.Create("Duel FX",data.Length,1,rate,false);
        clip.SetData(data,0);
        return clip;
    }

    void Pad(string name,float x,float width,System.Action<bool> press)
    {
        var pad=Block(stage,x,609,width,64,new Color32(50,41,67,255));
        pad.pickingMode=PickingMode.Position;
        Text(pad,name,0,0,width,64,21,Paper,TextAnchor.MiddleCenter);
        var bar=Block(pad,0,61,width,3,cyan);
        int id=-1;
        pad.RegisterCallback<PointerDownEvent>(e=>{
            if(id>=0) return;
            id=e.pointerId;
            pad.CapturePointer(id);
            bar.style.height=7; bar.style.top=57;
            press(true);
        });
        void Release(int pointer)
        {
            if(id!=pointer) return;
            id=-1;
            bar.style.height=3; bar.style.top=61;
            press(false);
            if(pad.HasPointerCapture(pointer)) pad.ReleasePointer(pointer);
        }
        pad.RegisterCallback<PointerUpEvent>(e=>Release(e.pointerId));
        pad.RegisterCallback<PointerCancelEvent>(e=>Release(e.pointerId));
        pad.RegisterCallback<PointerCaptureOutEvent>(e=>Release(e.pointerId));
    }

    void Restart()
    {
        duel.Restart();
        hitAt=-10;
        hold=0;
    }

    void UpdateFight()
    {
        if(frame==Time.frameCount) return;
        frame=Time.frameCount;
        float dt=Mathf.Min(.067f,Time.unscaledDeltaTime);
        var k=Keyboard.current;
        float dir=(right?1:0)-(left?1:0);
        if(k!=null)
        {
            if(k.rKey.wasPressedThisFrame) Restart();
            if(k.aKey.isPressed || k.leftArrowKey.isPressed) dir--;
            if(k.dKey.isPressed || k.rightArrowKey.isPressed) dir++;
            hold-=dt;
            if(k.jKey.wasPressedThisFrame || k.jKey.isPressed && hold<=0)
            {
                duel.Queue(Move.Jab);
                hold=.14f;
            }
            if(k.kKey.wasPressedThisFrame) duel.Queue(Move.Kick);
            if(k.spaceKey.wasPressedThisFrame) duel.Queue(Move.Dash);
        }
        int steps=Mathf.Max(1,Mathf.CeilToInt(dt*120));
        for(int i=0;i<steps;i++) duel.Tick(dt/steps,Mathf.Clamp(dir,-1,1));
        arena.Animate(dt);
        hp.style.width=443*duel.player.hp/100f;
        float w=443f*duel.enemy.hp/duel.enemy.maxHp;
        foe.style.left=1197-w; foe.style.width=w;
        dash.style.width=141*Mathf.Clamp01(1-duel.player.cooldown/.74f);
        wave.text=duel.round switch { 1=>"ROUND   01 / 03", 2=>"ROUND   02 / 03", _=>"ROUND   03 / 03" };
        combo.text=duel.counter>0?"完美闪身  /  反击！":duel.combo>=2?duel.combo+"   HITS":"";
        result.text=duel.Ended?(duel.player.hp==0?"败 北":"全 胜"):duel.delay>0?"K.O.":"";
        hint.text=duel.Ended && duel.delay<=0?"按 R 或轻触屏幕再战":"";
        float age=duel.clock-hitAt;
        damage.style.left=hitX-41;
        damage.style.top=297-age*158;
        damage.style.opacity=Mathf.Clamp01(1-age*2.8f);
    }
}
