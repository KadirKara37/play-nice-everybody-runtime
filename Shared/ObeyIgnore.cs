using System;
using System.Reflection;
using Barotrauma;
using HarmonyLib;

namespace PlayNice
{
    /// <summary>
    /// A crew member who is already on the way to an item gives it up when it is marked "ignore".
    ///
    /// The game looks at the mark only while a bot chooses what to fetch (AIObjectiveGetItem.CheckItem -> Item.HasAccess,
    /// which also covers the cabinet the item lies in). Once chosen, the item is fetched whatever is marked afterwards. When
    /// water comes in, the whole crew choose their diving suits within a second, so a mark set a moment later meant nothing.
    ///
    /// The mark is looked at again, on the item and on every container around it, at two moments: on every step of the walk
    /// (AIObjectiveGoTo.Act; while the bot walks, the game runs only that sub-objective, not the fetching itself) and right before
    /// the item is taken (AIObjectiveGetItem.Act). A marked one is treated like one that somebody else has taken: it goes on the
    /// objective's own list of ignored items and the bot looks for another; an objective for that one item only is given up.
    /// What the bot already has on them is left alone. Runs where the bots are decided: on the server and in single player.
    /// </summary>
    internal static class ObeyIgnore
    {
        private static MethodInfo reset;
        private static AccessTools.FieldRef<AIObjectiveGetItem, Item> targetOf, originalOf;

        internal static void Apply(Harmony harmony)
        {
            MethodInfo take = AccessTools.Method(typeof(AIObjectiveGetItem), "Act", new[] { typeof(float) });
            MethodInfo walk = AccessTools.Method(typeof(AIObjectiveGoTo), "Act", new[] { typeof(float) });
            reset = AccessTools.Method(typeof(AIObjectiveGetItem), "ResetInternal", Type.EmptyTypes);
            if (take == null || take.DeclaringType != typeof(AIObjectiveGetItem) || walk == null || walk.DeclaringType != typeof(AIObjectiveGoTo) || reset == null)
            {
                throw new MissingMethodException("AIObjectiveGetItem.Act / ResetInternal, AIObjectiveGoTo.Act");
            }
            targetOf = AccessTools.FieldRefAccess<AIObjectiveGetItem, Item>("targetItem");
            originalOf = AccessTools.FieldRefAccess<AIObjectiveGetItem, Item>("originalTarget");
            harmony.Patch(take, prefix: new HarmonyMethod(typeof(ObeyIgnore), nameof(BeforeTaking)));
            harmony.Patch(walk, prefix: new HarmonyMethod(typeof(ObeyIgnore), nameof(BeforeStep)));
        }

        private static bool Marked(Item item, Character bot)
        {
            int depth = 0;
            for (Item at = item; at != null && depth < 8; at = at.Container, depth++)
            {
                if (at.IgnoreByAI(bot)) { return true; }
            }
            return false;
        }

        /// <summary>True when the fetching was given up because of a mark (then this step is over).</summary>
        private static bool GaveUp(AIObjectiveGetItem fetch)
        {
            try
            {
                Item target = targetOf(fetch);
                if (target == null || target.Removed) { return false; }
                Character bot = fetch.character;
                if (bot == null || !bot.IsBot || !Marked(target, bot) || target.IsOwnedBy(bot)) { return false; }
                if (originalOf(fetch) != null)
                {
                    fetch.Abandon = true;
                    return true;
                }
                fetch.ignoredItems.Add(target);
                reset.Invoke(fetch, null);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool BeforeTaking(AIObjectiveGetItem __instance) => !GaveUp(__instance);

        public static bool BeforeStep(AIObjectiveGoTo __instance) => !(__instance.SourceObjective is AIObjectiveGetItem fetch && GaveUp(fetch));
    }
}
