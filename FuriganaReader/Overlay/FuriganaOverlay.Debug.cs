using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FuriganaReader.Core;

namespace FuriganaReader.Overlay;

/// <summary>Debug tools: the window inspector dump.</summary>
public sealed unsafe partial class FuriganaOverlay
{
    // Debug: writes every node of a window (id, type, position, size, text) to the log, so layouts of
    // game windows such as tooltips can be studied.
    private void DumpWindow(string name, AtkUnitBase* addon)
    {
        var lines = new List<string>();
        var root = addon->RootNode;
        lines.Add($"[Furigana] dump {name}: x={addon->X} y={addon->Y} scale={addon->Scale:0.###} " +
                  $"layer={(int)addon->DepthLayer} order={(int)(ushort)addon->DrawOrderIndex} " +
                  $"root={(root != null ? $"{root->Width}x{root->Height}" : "none")}");

        DumpNodes(&addon->UldManager, 0, lines);

        // The log keeps long messages, but splitting keeps each one easy to copy.
        for (var i = 0; i < lines.Count; i += 80)
            Plugin.Log.Information("{Message}", string.Join("\n", lines.GetRange(i, Math.Min(80, lines.Count - i))));
    }

    private static void DumpNodes(AtkUldManager* manager, int depth, List<string> lines)
    {
        if (depth > 6) return;

        var pad = new string(' ', depth * 2);
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null) continue;

            var parent = node->ParentNode != null ? node->ParentNode->NodeId.ToString() : "-";
            var vis = (node->NodeFlags & NodeFlags.Visible) != 0 ? "V" : "h";
            var line = $"{pad}#{node->NodeId} {node->Type} {vis} pos={node->X:0.#},{node->Y:0.#} " +
                       $"size={node->Width}x{node->Height} scale={node->ScaleX:0.##} parent={parent} prio={node->Priority} " +
                       $"alpha={node->Color.A}/{node->Alpha_2} draw={node->DrawFlags:X}";

            if (node->Type == NodeType.Text)
            {
                var tn = (AtkTextNode*)node;
                var text = TextUtil.Clean(tn->NodeText.ToString()).Replace('\n', '|');
                if (text.Length > 70) text = text[..70] + "...";
                line += $" font={tn->FontSize} align={tn->AlignmentFontType} lineSp={tn->LineSpacing} " +
                        $"color={tn->TextColor.R:X2}{tn->TextColor.G:X2}{tn->TextColor.B:X2}{tn->TextColor.A:X2} " +
                        $"edge={tn->EdgeColor.R:X2}{tn->EdgeColor.G:X2}{tn->EdgeColor.B:X2}{tn->EdgeColor.A:X2} text={text}";
            }
            else if (node->Type == NodeType.NineGrid)
            {
                var ng = (AtkNineGridNode*)node;
                line += $" grid={ng->TopOffset},{ng->BottomOffset},{ng->LeftOffset},{ng->RightOffset}" +
                        $" color={node->Color.R:X2}{node->Color.G:X2}{node->Color.B:X2}{node->Color.A:X2}" +
                        $" add={node->AddRed},{node->AddGreen},{node->AddBlue} mul={node->MultiplyRed},{node->MultiplyGreen},{node->MultiplyBlue}" +
                        DescribePart(ng->PartsList, ng->PartId);
            }
            else if (node->Type == NodeType.Image)
            {
                var img = (AtkImageNode*)node;
                line += $" color={node->Color.R:X2}{node->Color.G:X2}{node->Color.B:X2}{node->Color.A:X2}" +
                        DescribePart(img->PartsList, img->PartId);
            }

            lines.Add(line);

            if ((int)node->Type >= 1000)
            {
                var component = ((AtkComponentNode*)node)->Component;
                if (component != null)
                {
                    // Lists keep their own row counts; rows past them can keep old text without being shown.
                    var kind = component->GetComponentType();
                    if (kind == ComponentType.TreeList)
                    {
                        var tree = (AtkComponentTreeList*)component;
                        lines[^1] += $" [TreeList items={tree->ItemCount} visible={tree->VisibleItemCount} listLength={tree->AtkComponentList.ListLength}]";
                    }
                    else if (kind == ComponentType.List)
                    {
                        var list = (AtkComponentList*)component;
                        lines[^1] += $" [List length={list->ListLength} first={list->FirstVisibleItemIndex} visibleItems={list->NumVisibleItems}]";
                    }
                    else
                    {
                        lines[^1] += $" [{kind}]";
                    }

                    DumpNodes(&component->UldManager, depth + 1, lines);
                }
            }
        }
    }

    // The texture and the piece of it a picture node shows (for copying the game's artwork).
    private static string DescribePart(AtkUldPartsList* parts, uint partId)
    {
        try
        {
            if (parts == null || partId >= parts->PartCount) return " part=none";

            var part = &parts->Parts[partId];
            var path = "?";
            var asset = part->UldAsset;
            if (asset != null && asset->AtkTexture.Resource != null &&
                asset->AtkTexture.Resource->TexFileResourceHandle != null)
            {
                path = asset->AtkTexture.Resource->TexFileResourceHandle->ResourceHandle.FileName.ToString();
            }

            return $" part={partId} uv={part->U},{part->V} {part->Width}x{part->Height} tex={path}";
        }
        catch
        {
            return " part=?";
        }
    }
}
