using UnityEngine;

public enum HexParityType
{
    [InspectorName("偶数行低位")]
    Even = 0,
    [InspectorName("奇数行低位")]
    Odd = 1
}

public enum HexFacingType
{
    [InspectorName("尖角上下")]
    Up = 0,
    [InspectorName("尖角左右")]
    Right = 1
}
