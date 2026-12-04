using System.Linq;

namespace SpectralMapTools
{
    // Run categories. 100% = all 22 teeth + all 8 body bag items; Teeth% = the 22 teeth; Bodybag% = the 8 items.
    // Each category has its own splits, personal best, gold splits, stats and practice points (100% keeps the original files).
    public partial class Plugin
    {
        public static readonly string[] CategoryNames = { "100%", "Teeth%", "Bodybag%" };
        static readonly string[] CategorySuffix = { "", "_teeth", "_bodybag" };
        public int category;
        Opt optCategory;
        public string CategoryName { get { return CategoryNames[category]; } }
        static string Suffix { get { return CategorySuffix[Inst != null ? Inst.category : 0]; } }
        static Plugin Inst;

        void InitCategory()
        {
            Inst = this;
            optCategory = Cfg.Bind("Category", "100%");
            int i = System.Array.IndexOf(CategoryNames, optCategory.Value); category = i < 0 ? 0 : i;
        }

        public void SetCategory(int c)
        {
            if (c == category) return;
            if (timerRunning) { Say("Finish or reset the run before changing category"); return; }
            category = c; optCategory.Value = CategoryNames[c]; Cfg.Save();
            ghostLoaded = false; hardParts = null;
            LoadSplits(); Say("Category: " + CategoryName);
        }

        public void ClearPb() { try { System.IO.File.Delete(PbPath); } catch { } LoadSplits(); }

        bool CategoryNeedsTeeth { get { return category != 2; } }
        bool CategoryNeedsItems { get { return category != 1; } }
        bool CategoryDone(int teeth, int items) { return (!CategoryNeedsTeeth || teeth >= TeethGoal) && (!CategoryNeedsItems || items >= ItemsGoal); }

        // the 100% route filtered down to the category's splits
        static string DefaultSplitsFor(int c)
        {
            if (c == 0) return DefaultSplits;
            var keep = c == 1 ? "tooth:" : "item:";
            return string.Join("\n", DefaultSplits.Split('\n').Where(l => l.StartsWith("#") || l.StartsWith(keep) || l.Trim().Length == 0)) + "\n";
        }

        public string ProgressText()
        {
            string t = "teeth " + System.Math.Max(0, teethNow) + " / " + TeethGoal, it = "items " + System.Math.Max(0, itemCount) + " / " + ItemsGoal;
            return CategoryName + "   ·   " + (category == 0 ? t + "   ·   " + it : category == 1 ? t : it);
        }
    }
}
