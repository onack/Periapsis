// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;

// The localizer's grammar helper in the game's first-pass assembly (modsigs of the background-simulation mod: Lingoona.Grammar.useGrammar).
namespace Lingoona
{
    /// <summary>Grammar tags in localized text: the text is returned with its <c>&lt;&lt;n&gt;&gt;</c> placeholders filled in order, tags left out [H].</summary>
    public static class Grammar
    {
        public static string useGrammar(string text, List<string> args)
        {
            if (text == null)
                return "";
            if (args != null)
                for (var i = 0; i < args.Count; i++)
                    text = text.Replace("<<" + (i + 1) + ">>", args[i]);
            return text;
        }
    }
}
