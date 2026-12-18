using Core;
using UnityEngine;

[SkipSetChangeFlag]
public sealed class World : STree
{
    public World() : base()
    {
        gameObject = new("World");
        if (Application.isPlaying)
        {
            GameObject.DontDestroyOnLoad(gameObject);
            gameObject.AddComponent<OnBeforeUpdate>();
            gameObject.AddComponent<OnUpdate>();
        }
        else
            gameObject.hideFlags |= HideFlags.HideInHierarchy;
        transform = gameObject.transform;
    }
    public GameObject gameObject { get; private set; }
    public Transform transform { get; private set; }

    public override void Dispose()
    {
        base.Dispose();
        GameObject.DestroyImmediate(gameObject);
    }
}
