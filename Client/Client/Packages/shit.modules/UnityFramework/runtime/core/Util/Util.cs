using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

public static partial class Util
{
    public static T GetOrAddComponent<T>(this GameObject target) where T : Component
    {
        var c = target.GetComponent<T>();
        if (c) return c;
        return target.AddComponent<T>();
    }
    public static void Clear(this GraphicsBuffer graphicsBuffer)
    {
        int len = graphicsBuffer.count * graphicsBuffer.stride;
        var tmp = ArrayPool<byte>.Shared.Rent(len);
          
        Array.Clear(tmp, 0, tmp.Length);
        graphicsBuffer.SetData(tmp, 0, 0, len);

        ArrayPool<byte>.Shared.Return(tmp);
    }

    public static void SetChildCnt(this Transform parent, int count, GameObject res = null, bool destroyMore = false)
    {
        if (parent == null)
        {
            Loger.Error("error parent = null");
            return;
        }

        if (count < 0)
        {
            Loger.Error("error count =" + count);
            return;
        }

        int childCnt = parent.childCount;
        if (count == 0)
        {
            if (childCnt > 0)
            {
                for (int i = childCnt; i > 1; i--)
                {
                    if (destroyMore)
                        SLoader.ReleaseOrDestroy(parent.GetChild(i - 1).gameObject);
                    else
                        parent.GetChild(i - 1).gameObject.SetActive(false);
                }

                //第一个是源物体  不删除
                parent.GetChild(0).gameObject.SetActive(false);
            }
        }
        else
        {
            if (childCnt <= 0)
            {
                Loger.Error("error childCnt=0");
                return;
            }

            if (res == null)
                res = parent.GetChild(0).gameObject;

            for (int i = childCnt; i < count; i++)
                UnityEngine.Object.Instantiate(res, parent);

            for (int i = childCnt; i > count; i--)
            {
                if (destroyMore)
                    SLoader.ReleaseOrDestroy(parent.GetChild(i - 1).gameObject);
                else
                    parent.GetChild(i - 1).gameObject.SetActive(false);
            }

            for (int i = 0; i < count; i++)
                parent.GetChild(i).gameObject.SetActive(true);
        }
    }
}
