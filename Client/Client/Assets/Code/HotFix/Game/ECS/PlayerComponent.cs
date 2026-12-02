using Core;
using System;
using System.Collections.Generic;
using System.Text;
using Unity.Cinemachine;
using Unity.Mathematics;
using UnityEngine;

class PlayerComponent : SComponent
{
    public WorldScene scene;
    public int2 xy { get; set; } = int.MinValue;
    public int2 center { get; set; } = int.MinValue;

    PlayerControl ctr = new();
    PlayingComponent playing;
    MoveComponent move;

    [InSystem]
    static void In(PlayerComponent player, PlayingComponent playing, MoveComponent move)
    {
        player.ctr.PlayerMove.performed += player.input;
        player.ctr.PlayerMove.canceled += player.cancel;
        player.playing = playing;
        player.move = move;
    }
    [InSystem]
    static void In(PlayerComponent player, GameObjectComponent gc)
    {
        BaseCamera.SetCamera(new LockingCamera(Camera.main.GetComponent<CinemachineBrain>()));
        BaseCamera.Current.Init(gc.gameRoot);
    }
    [OutSystem]
    static void Out(PlayerComponent player, PlayingComponent c, MoveComponent move)
    {
        player.ctr.PlayerMove.performed -= player.input;
        player.ctr.PlayerMove.canceled -= player.cancel;
    }

    [OutSystem]
    static void Out(PlayerComponent player)
    {
        player.ctr.Dispose();
    }
    [ChangeSystem]
    static void Change(TransformComponent transform, PlayerComponent player)
    {
        int2 xy = Hex.GetGridxy(transform.position.xz);
        if (!xy.Equals(player.xy))
        {
            player.xy = xy;
            var center = Hex.GetQuadCenterGrid(xy);
            if (!player.center.Equals(center))
            {
                player.center = center;
                player.scene.CreateRoundGrid(player.center, player.xy);
            }
            player.scene.GridChange(player.xy);
        }
    }



    void input(UnityEngine.InputSystem.InputAction.CallbackContext e)
    {
        playing.Play("RUN00_F");
        float2 dir = e.ReadValue<Vector2>();
        move.Direction = new float3(dir.x, 0, dir.y);
    }
    void cancel(UnityEngine.InputSystem.InputAction.CallbackContext e)
    {
        playing.Play("WAIT00");
        move.Direction = 0;
    }
}
