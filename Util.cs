using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;

namespace FarmingInventoryCounters;

/// <summary>Small helpers for looking things up in the game's UI.</summary>
internal static class Util
{
    /// <summary>Finds the first node whose C# type has this name (searches hidden branches too).</summary>
    public static Node? FindNodeByTypeName(Node start, string typeName, int budget)
    {
        var stack = new Stack<Node>();
        stack.Push(start);

        while (stack.Count > 0 && budget-- > 0)
        {
            var node = stack.Pop();
            if (!GodotObject.IsInstanceValid(node))
                continue;
            if (node.GetType().Name == typeName)
                return node;

            int count = node.GetChildCount();
            for (int i = count - 1; i >= 0; i--)
                stack.Push(node.GetChild(i));
        }
        return null;
    }

    /// <summary>Reads a property (even a private one) from an object or its base classes.</summary>
    public static object? GetPropertyValue(object? instance, string propertyName)
    {
        if (instance is null)
            return null;

        for (var type = instance.GetType(); type is not null; type = type.BaseType)
        {
            var property = type.GetProperty(
                propertyName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

            if (property is null)
                continue;

            try { return property.GetValue(instance); }
            catch { return null; }
        }
        return null;
    }

    /// <summary>Reads a property or a field (even a private one) from an object or its base classes.</summary>
    public static object? GetMemberValue(object? instance, string name)
    {
        if (instance is null)
            return null;

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (var type = instance.GetType(); type is not null; type = type.BaseType)
        {
            try
            {
                var property = type.GetProperty(name, flags);
                if (property is not null)
                    return property.GetValue(instance);

                var field = type.GetField(name, flags);
                if (field is not null)
                    return field.GetValue(instance);
            }
            catch
            {
                return null;
            }
        }
        return null;
    }

    /// <summary>The theme in effect at a node: the first Theme found on it or on one of its parents.</summary>
    public static Theme? ThemeOf(Node? start)
    {
        for (Node? node = start; node is not null; node = node.GetParent())
        {
            if (node is Control control && control.Theme is not null)
                return control.Theme;
        }
        return null;
    }
}
