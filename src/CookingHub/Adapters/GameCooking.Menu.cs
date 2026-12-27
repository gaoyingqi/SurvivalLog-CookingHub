using System;
using System.Collections.Generic;
using CookingHub.Core;
using ExiledToolkit.Game;
using GameCore.HotUpdate;
using GameCore.HotUpdate.Battle.Logic;

namespace CookingHub.Adapters;

/// <summary>
/// What only the picture menu reads: the player's five needs, and every kind of furniture that cooks with the recipes
/// it takes. Both are read only while the menu is on.
/// </summary>
internal sealed partial class GameCooking
{
    /// <summary>The needs, by the game's attribute ids, in the order a dish's gives list them.</summary>
    private static readonly int[] NeedIds = { 1, 2, 3, 4, 5 };

    /// <summary>Each need's maximum. The game keeps them as whole numbers, so they go through the int read.</summary>
    private static readonly int[] MaxIds = { 101, 102, 103, 104, 105 };

    private (IntPtr Config, bool IsChinese) _cookersKey;
    private IReadOnlyList<Cooker>? _cookers;

    /// <summary>Set by the session while the picture menu is on.</summary>
    public bool ReadsPictureMenu { get; set; }

    /// <summary>The level the game lets the player pick Mix or Individual at (Reducer_Web_Cooking.GetPickDishUnlockLevel).</summary>
    private int _pickDishLevel = Kitchen.ShippedPickDishLevel;

    private void ReadPickDishLevel(ConfigManager config)
    {
        var pickDish = config.TryGet_Config_GlobalSetting("CookingPickDish_UnlockLevel");

        _pickDishLevel = pickDish == null ? Kitchen.ShippedPickDishLevel : (int)pickDish.Params2;
    }

    /// <summary>Adds what only the picture menu shows to a kitchen read; a kitchen as it was when the menu is off.</summary>
    private Kitchen WithMenu(Kitchen kitchen, ConfigManager config, LeadingRole role, bool isChinese) =>
        ReadsPictureMenu ? kitchen with { Stats = StatsOf(role), Cookers = CookersOf(config, isChinese) } : kitchen;

    public PlayerStats? ReadStats()
    {
        try
        {
            return LoadedGame() is { } game ? StatsOf(game.Role) : null;
        }
        catch (Exception ex)
        {
            ReportOnce("needs read", ex);

            return null;
        }
    }

    /// <summary>
    /// The needs the way the game draws its own bars (AttributeComponent.SyncAttr2UI): the value from its float total,
    /// the maximum a whole number. A need the player lacks reads 0 of 0.
    /// </summary>
    private static PlayerStats? StatsOf(LeadingRole role)
    {
        var attributes = AgentTools.GetAgentComponent<AttributeComponent>(role);

        if (attributes?.AttrDict == null) return null;

        var now = new int[PlayerStats.Count];
        var max = new int[PlayerStats.Count];

        for (var i = 0; i < PlayerStats.Count; i++)
        {
            if (!attributes.AttrDict.ContainsKey((AttrName)NeedIds[i]) || !attributes.AttrDict.ContainsKey((AttrName)MaxIds[i])) continue;

            now[i] = (int)Math.Round(attributes.GetTotalValue_Float((AttrName)NeedIds[i]));
            max[i] = attributes.GetTotalValue_Int((AttrName)MaxIds[i]);
        }

        return new PlayerStats(now, max);
    }

    /// <summary>
    /// Every furniture row with a cook row, by its name, with the recipes that cook row takes. Read from the tables, so a
    /// stove another mod adds is listed like any other. Read once per config and language.
    /// </summary>
    private IReadOnlyList<Cooker> CookersOf(ConfigManager config, bool isChinese)
    {
        var key = (config.Pointer, isChinese);

        if (_cookers != null && _cookersKey == key) return _cookers;

        var cookers = new List<Cooker>();
        var rows = config._Config_Furniture_Dict;

        if (rows != null)
        {
            foreach (var row in rows.Values)
            {
                var cook = row == null || row.CookFurnitureID <= 0 ? null : CookRow(config, row.CookFurnitureID);

                if (row == null || cook == null) continue;

                var name = GameNames.Translate(config, row.Name) ?? $"Furniture {row.ID}";

                cookers.Add(new Cooker(name, AllowedOn(config, row.CookFurnitureID, cook)));
            }
        }

        _cookersKey = key;

        return _cookers = cookers;
    }
}
