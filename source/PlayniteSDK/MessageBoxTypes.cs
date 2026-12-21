namespace Playnite.SDK
{
    // Replacements for the WPF System.Windows.MessageBox* enums, which do not exist
    // in Avalonia. Names and numeric values match WPF so plugin ports only need to
    // change their using directives.

    /// <summary>
    /// Message box result.
    /// </summary>
    public enum MessageBoxResult
    {
        /// <summary></summary>
        None = 0,
        /// <summary></summary>
        OK = 1,
        /// <summary></summary>
        Cancel = 2,
        /// <summary></summary>
        Yes = 6,
        /// <summary></summary>
        No = 7
    }

    /// <summary>
    /// Buttons shown in a message box.
    /// </summary>
    public enum MessageBoxButton
    {
        /// <summary></summary>
        OK = 0,
        /// <summary></summary>
        OKCancel = 1,
        /// <summary></summary>
        YesNoCancel = 3,
        /// <summary></summary>
        YesNo = 4
    }

    /// <summary>
    /// Icon shown in a message box.
    /// </summary>
    public enum MessageBoxImage
    {
        /// <summary></summary>
        None = 0,
        /// <summary></summary>
        Error = 16,
        /// <summary></summary>
        Hand = 16,
        /// <summary></summary>
        Stop = 16,
        /// <summary></summary>
        Question = 32,
        /// <summary></summary>
        Exclamation = 48,
        /// <summary></summary>
        Warning = 48,
        /// <summary></summary>
        Asterisk = 64,
        /// <summary></summary>
        Information = 64
    }
}
