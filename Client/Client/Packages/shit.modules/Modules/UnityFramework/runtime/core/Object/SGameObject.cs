using Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

public class SGameObject : STree
{
    public SGameObject(SGameObjectType type = SGameObjectType.LogicRoot)
    {
        this.KV = this.AddComponent<KVComponent>();
        this.Transform = this.AddComponent<TransformComponent>();
        this.GameObject = this.AddComponent(new GameObjectComponent(type));
        this.Playing = this.AddComponent<PlayingComponent>();
        this.PlayingStep = this.AddComponent<PlayingStepComponent>();
        this.PlayingStep.Enable = false;
    }

    [SkipSetChangeFlag]
    public KVComponent KV { get; private set; }
    [SkipSetChangeFlag]
    public TransformComponent Transform { get; private set; }
    [SkipSetChangeFlag]
    public GameObjectComponent GameObject { get; private set; }
    [SkipSetChangeFlag]
    public PlayingComponent Playing { get; private set; }
    [SkipSetChangeFlag]
    public PlayingStepComponent PlayingStep { get; private set; }
}
