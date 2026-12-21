using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Input;

namespace Playnite
{
    public class HotKey
    {
        public Key Key { get; }
        public KeyModifiers Modifiers { get; }

        public HotKey(Key key, KeyModifiers modifiers)
        {
            Key = key;
            Modifiers = modifiers;
        }

        public override string ToString()
        {
            var str = "";
            if (Modifiers.HasFlag(KeyModifiers.Control))
            {
                str += "Ctrl + ";
            }

            if (Modifiers.HasFlag(KeyModifiers.Shift))
            {
                str += "Shift + ";
            }

            if (Modifiers.HasFlag(KeyModifiers.Alt))
            {
                str += "Alt + ";
            }

            if (Modifiers.HasFlag(KeyModifiers.Meta))
            {
                str += "Win + ";
            }

            return str += Key.ToString();
        }
    }
}
