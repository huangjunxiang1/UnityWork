using UnityEngine;

partial class KingdomScene
{
    readonly float[] treasuryHistory = new float[32];
    int historyHead, historyCount;
    int decree = -1;
    float nextCouncil;
    static readonly string[] Decrees = { "筑城", "备边", "开仓" };
    static readonly string[] Outcomes = { "集中基建支出，加快在建工程。", "增加军费，优先招募守军。", "增加民生支出，各户获得粮食。" };
    static readonly Color Parchment = new(.94f,.87f,.69f);
    static readonly Color Brass = new(.81f,.65f,.37f);

    void RecordTreasury()
    {
        treasuryHistory[historyHead] = _kingdom.Treasury;
        historyHead = (historyHead + 1) % treasuryHistory.Length;
        historyCount = Mathf.Min(historyCount + 1, treasuryHistory.Length);
    }

    void IssueDecree(int choice)
    {
        if (_day < nextCouncil) return;
        decree = choice;
        nextCouncil = _day + 90;
        for (int i = 0; i < 4; i++)
            _kingdom.Allocation[i] = i == choice ? .65f : i == 3 ? .05f : .15f;
    }

    void DrawCouncil()
    {
        float scale = Mathf.Min(1.75f, Screen.height / 660f, Screen.width / 420f);
        if (scale <= 0) return;
        Rect Area(float x,float y,float w,float h) => new Rect(x*scale,y*scale,w*scale,h*scale);
        void Fill(float x,float y,float w,float h,Color c) => _hud.Fill(Area(x,y,w,h),c);
        void Text(float x,float y,string value,int size,Color c) =>
            _hud.Text(Area(x,y,292,30),value,Mathf.RoundToInt(size*scale),c,TextAnchor.UpperLeft);
        Fill(18,20,304,196,new Color(.04f,.055f,.05f,.24f));
        Fill(16,16,304,196,new Color(.075f,.14f,.14f,.97f));
        Fill(16,16,3,196,Brass);
        Fill(30,59,276,1,new Color(.56f,.48f,.32f,.7f));
        Text(30,23,"河谷议事厅",22,Parchment);
        Text(215,31,_paused ? "已暂停" : $"第 {(int)_day} 天",13,Brass);
        Text(30,63,$"人口  {_citizens.Count}     户数  {_families.Count}     国库  {_kingdom.Treasury:N0}",15,Parchment);
        float peak=1;
        for(int i=0;i<historyCount;i++) peak=Mathf.Max(peak,treasuryHistory[i]);
        for(int i=0;i<historyCount;i++)
        {
            int n=(historyHead-historyCount+i+treasuryHistory.Length)%treasuryHistory.Length;
            float h=Mathf.Max(1, treasuryHistory[n]/peak*22);
            Fill(31+i*8.5f,109-h,6,h,new Color(.39f,.72f,.62f));
        }
        Text(30,110,decree<0 ? "选择本季政令，决定未来九十天的预算。" : Outcomes[decree],13,Parchment);
        for(int i=0;i<3;i++)
        {
            var button=new Rect(30+i*93,141,86,29);
            bool selected=i==decree;
            bool ready=_day>=nextCouncil;
            Color ink=selected?Parchment:ready?new Color(.80f,.86f,.78f):new Color(.46f,.56f,.51f);
            Color surface=selected?new Color(.31f,.31f,.19f):new Color(.14f,.23f,.22f);
            _hud.Decree(i,Decrees[i],Area(button.x,button.y,button.width,button.height),ready,selected,ink,surface);
        }
        Text(30,177,_day<nextCouncil ? $"下次议事  ·  {Mathf.CeilToInt(nextCouncil-_day)} 天" : "滚轮缩放   ·   方向键巡视   ·   空格暂停",12,Brass);
    }
}
