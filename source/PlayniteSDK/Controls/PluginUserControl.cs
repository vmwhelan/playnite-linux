using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;

namespace Playnite.SDK.Controls
{
    /// <summary>
    ///
    /// </summary>
    public class PluginUserControl : UserControl
    {
        private static ILogger logger = LogManager.GetLogger();

        /// <summary>
        ///
        /// </summary>
        public Game GameContext
        {
            get
            {
                return (Game)GetValue(GameContextProperty);
            }

            set
            {
                SetValue(GameContextProperty, value);
            }
        }

        /// <summary>
        ///
        /// </summary>
        public static readonly StyledProperty<Game> GameContextProperty =
            AvaloniaProperty.Register<PluginUserControl, Game>(nameof(GameContext));

        static PluginUserControl()
        {
            GameContextProperty.Changed.AddClassHandler<PluginUserControl>((obj, e) =>
            {
                try
                {
                    obj.GameContextChanged(e.OldValue as Game, e.NewValue as Game);
                }
                catch (Exception exc)
                {
                    logger.Error(exc, $"GameContextChanged from {obj.GetType().Name} plugin control failed.");
                }
            });
        }

        /// <summary>
        ///
        /// </summary>
        /// <param name="oldContext"></param>
        /// <param name="newContext"></param>
        public virtual void GameContextChanged(Game oldContext, Game newContext)
        {
        }
    }
}