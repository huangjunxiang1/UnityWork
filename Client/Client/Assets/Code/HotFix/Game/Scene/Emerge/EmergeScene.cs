using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Unity.Mathematics;
using UnityEngine;

[Scene(AssetsID.Res.scene.Emerge)]
public class EmergeScene : Scene
{
    ComputeShader_Emerge emerge = new();
    Material material;
    public override void OnEnter()
    {
        emerge.kingLand = new UnityEngine.GraphicsBuffer(UnityEngine.GraphicsBuffer.Target.Structured, Define.Emerge_SceneSize.x * Define.Emerge_SceneSize.y, sizeof(int));
        emerge.kingLand.Clear();

        emerge.unitLand = new UnityEngine.GraphicsBuffer(UnityEngine.GraphicsBuffer.Target.Structured, Define.Emerge_SceneSize.x * Define.Emerge_SceneSize.y, sizeof(int));
        emerge.unitLand.Clear();

        emerge.unitCenter = new UnityEngine.GraphicsBuffer(UnityEngine.GraphicsBuffer.Target.Structured, Define.Emerge_SceneSize.x * Define.Emerge_SceneSize.y, sizeof(int));
        emerge.unitCenter.Clear();

        emerge.pheromoneLand = new UnityEngine.GraphicsBuffer(UnityEngine.GraphicsBuffer.Target.Structured, Define.Emerge_SceneSize.x * Define.Emerge_SceneSize.y, sizeof(int));
        emerge.pheromoneLand.Clear();

        emerge.unitDir = new UnityEngine.GraphicsBuffer(UnityEngine.GraphicsBuffer.Target.Structured, Define.Emerge_SceneSize.x * Define.Emerge_SceneSize.y, sizeof(int));
        emerge.unitDir.Clear();

        material = new Material(Loader.Load<Shader>(AssetsID.Res.shader.EmergeView));
        material.SetBuffer(ShaderProperties.Shader_Graphs_EmergeView.PT_kingLand, emerge.kingLand);
        material.SetBuffer(ShaderProperties.Shader_Graphs_EmergeView.PT_unitLand, emerge.unitLand);

        int[] tmp = new int[emerge.kingLand.count];
        for (int i = 0; i < 3; i++)
        {
            int index = Util.RandomInt(0, emerge.kingLand.count);
            tmp[index] = i + 1;
        }
        emerge.kingLand.SetData(tmp, 0, 0, tmp.Length);
        EmergeRenderFeature.ActiveMaterial = material;
    }
    public override void Dispose()
    {
        if (EmergeRenderFeature.ActiveMaterial == material) EmergeRenderFeature.ActiveMaterial = null;
        if (material) UnityEngine.Object.Destroy(material);
        emerge.Dispose();
        base.Dispose();
    }

    [Timer(0, -1)]
    void update0()
    {
        emerge.kn_unitAction_Dispatch(Define.Emerge_SceneSize);
    }
    [Timer(1,-1)]
    void update()
    {
        emerge._RandomSeed = Util.RandomInt();
        emerge._ExpandChance = 0.5f;
        emerge.kn_mapReSize_Dispatch(Define.Emerge_SceneSize);
    }
    [Timer(5, -1)]
    void update2()
    {
        emerge._SpawnSeed = Util.RandomInt();
        emerge._SpawnChance = 0.001f;
        emerge._GeneralRate = 0.01f;
        emerge.kn_spawnUnit_Dispatch(Define.Emerge_SceneSize);
    }
}
