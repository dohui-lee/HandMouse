using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class MouseManager : MonoBehaviour
{
    public static MouseManager Instance;

    public RectTransform Cursor;
    public RectTransform TargetWindow;

    private void Awake()
    {
        Instance = this;
    }
}
