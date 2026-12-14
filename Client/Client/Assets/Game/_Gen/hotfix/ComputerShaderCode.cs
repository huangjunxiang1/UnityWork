using UnityEngine;
using Unity.Mathematics;

public partial class ComputeShader_GridCulling
{
    public ComputeShader_GridCulling()
    {
        this.Shader = Game.Loader.Load<ComputeShader>(AssetAddresses.Res.Module.World_GridCulling);
        Culling_kernel = Shader.FindKernel("Culling");
    }

    public ComputeShader Shader { get; private set; }

    int _maxBatchInstance;
    public int maxBatchInstance
    {
        get => _maxBatchInstance;
        set
        {
            _maxBatchInstance = value;
            Shader.SetInt("maxBatchInstance", value);
        }
    }

    int2 _playerPos_xy;
    public int2 playerPos_xy
    {
        get => _playerPos_xy;
        set
        {
            _playerPos_xy = value;
            Shader.SetInts("playerPos_xy", value[0], value[1]);
        }
    }

    public int Culling_kernel { get; private set; }

    GraphicsBuffer _tree_Visible;
    public GraphicsBuffer tree_Visible
    {
        get => _tree_Visible;
        set
        {
            if (_tree_Visible == value) return;
            if (_tree_Visible != null && _tree_Visible.IsValid())
                _tree_Visible.Dispose();
            _tree_Visible = value;
            if (value != null && value.IsValid())
            {
                Shader.SetBuffer(Culling_kernel, "tree_Visible", value);
            }
        }
    }


    GraphicsBuffer _tree_args;
    public GraphicsBuffer tree_args
    {
        get => _tree_args;
        set
        {
            if (_tree_args == value) return;
            if (_tree_args != null && _tree_args.IsValid())
                _tree_args.Dispose();
            _tree_args = value;
            if (value != null && value.IsValid())
            {
                Shader.SetBuffer(Culling_kernel, "tree_args", value);
            }
        }
    }


    GraphicsBuffer _tree_datas;
    public GraphicsBuffer tree_datas
    {
        get => _tree_datas;
        set
        {
            if (_tree_datas == value) return;
            if (_tree_datas != null && _tree_datas.IsValid())
                _tree_datas.Dispose();
            _tree_datas = value;
            if (value != null && value.IsValid())
            {
                Shader.SetBuffer(Culling_kernel, "tree_datas", value);
            }
        }
    }


    GraphicsBuffer _wall_Visible;
    public GraphicsBuffer wall_Visible
    {
        get => _wall_Visible;
        set
        {
            if (_wall_Visible == value) return;
            if (_wall_Visible != null && _wall_Visible.IsValid())
                _wall_Visible.Dispose();
            _wall_Visible = value;
            if (value != null && value.IsValid())
            {
                Shader.SetBuffer(Culling_kernel, "wall_Visible", value);
            }
        }
    }


    GraphicsBuffer _wall_args;
    public GraphicsBuffer wall_args
    {
        get => _wall_args;
        set
        {
            if (_wall_args == value) return;
            if (_wall_args != null && _wall_args.IsValid())
                _wall_args.Dispose();
            _wall_args = value;
            if (value != null && value.IsValid())
            {
                Shader.SetBuffer(Culling_kernel, "wall_args", value);
            }
        }
    }


    GraphicsBuffer _wall_datas;
    public GraphicsBuffer wall_datas
    {
        get => _wall_datas;
        set
        {
            if (_wall_datas == value) return;
            if (_wall_datas != null && _wall_datas.IsValid())
                _wall_datas.Dispose();
            _wall_datas = value;
            if (value != null && value.IsValid())
            {
                Shader.SetBuffer(Culling_kernel, "wall_datas", value);
            }
        }
    }

    public void Culling_Dispatch(int2 dispatch_xy) => Culling_Dispatch(dispatch_xy.x, dispatch_xy.y);
    public void Culling_Dispatch(int3 dispatch_xyz) => Culling_Dispatch(dispatch_xyz.x, dispatch_xyz.y, dispatch_xyz.z);
    public void Culling_Dispatch(int dispatch_x = 1, int dispatch_y = 1, int dispatch_z = 1)
    {
        Shader.GetKernelThreadGroupSizes(Culling_kernel, out uint x, out uint y, out uint z);
        dispatch_x = (dispatch_x - 1) / (int)x + 1;
        dispatch_y = (dispatch_y - 1) / (int)y + 1;
        dispatch_z = (dispatch_z - 1) / (int)z + 1;
        Culling_DispatchThreadXYZ(dispatch_x, dispatch_y, dispatch_z);
    }
    public void Culling_DispatchThreadXYZ(int threadx = 1, int thready = 1, int threadz = 1) => Shader.Dispatch(Culling_kernel, threadx, thready, threadz);

    public void Dispose()
    {
        if (_tree_Visible != null && _tree_Visible.IsValid())
            _tree_Visible.Dispose();
        if (_tree_args != null && _tree_args.IsValid())
            _tree_args.Dispose();
        if (_tree_datas != null && _tree_datas.IsValid())
            _tree_datas.Dispose();
        if (_wall_Visible != null && _wall_Visible.IsValid())
            _wall_Visible.Dispose();
        if (_wall_args != null && _wall_args.IsValid())
            _wall_args.Dispose();
        if (_wall_datas != null && _wall_datas.IsValid())
            _wall_datas.Dispose();
    }
}
