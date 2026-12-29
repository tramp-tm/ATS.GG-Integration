using System;
using System.Collections.Generic;

namespace UnityEngine;

public enum KeyCode { None, F8, F9 }
public enum EventType { Repaint, KeyDown, KeyUp, Used }
public class Event
{
    public static Event current = new();
    public EventType type;
    public KeyCode keyCode;
    public void Use() => type = EventType.Used;
}
public record struct Vector2(float x, float y) { public static Vector2 zero => default; }
public struct Rect(float left, float top, float w, float h)
{
    public float x = left, y = top, width = w, height = h;
}
public static class Screen { public static int width = 1280, height = 720; }
public class GUIContent { public string text; }
public class GUIStyle
{
    public GUIStyle() { }
    public GUIStyle(GUIStyle source) { wordWrap = source.wordWrap; }
    public bool wordWrap;
    public float CalcHeight(GUIContent content, float width) => 20;
}
public class GUISkin { public GUIStyle label = new(), button = new(); }
public static class GUI
{
    public static GUISkin skin = new();
    public static Color color = new(1, 1, 1), backdrop;
    public static void DrawTexture(Rect rect, Texture2D texture) => backdrop = color;
    public static readonly List<string> Lines = new();
    public static readonly List<string> Buttons = new();
    public static string Click;
    public static bool enabled = true;
    public static Rect Window(int id, Rect rect, Action<int> draw, string title)
    { Lines.Add(title); draw(id); return rect; }
    public static void DragWindow(Rect rect) { }
    public static void Label(Rect rect, string text) => Lines.Add(text);
    public static bool Button(Rect rect, string text, GUIStyle style = null)
    {
        Buttons.Add(text);
        if (!enabled || Click != text) return false;
        Click = null;
        return true;
    }
    public static Vector2 BeginScrollView(Rect rect, Vector2 scroll, Rect view) => scroll;
    public static void EndScrollView() { }
}
