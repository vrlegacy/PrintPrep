using System.ComponentModel;
using System.Printing;
using System.Printing.Interop;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PrintPrep.App.Printing;

/// <summary>
/// Opens the printer driver's own settings window (for the G2010: Canon's "Printing Preferences"
/// with its Quick Setup, Main, Page Setup and Maintenance tabs), filled in from a print ticket, and
/// returns what the user confirmed. This is the same window Windows shows from the printer's
/// Printing Preferences, so all of Canon's settings are available.
/// </summary>
public static class DriverDialog
{
    private const int DM_OUT_BUFFER = 2;
    private const int DM_IN_PROMPT = 4;
    private const int DM_IN_BUFFER = 8;
    private const int IDOK = 1;

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinter(string printerName, out IntPtr printer, IntPtr defaults);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr printer);

    [DllImport("winspool.drv", EntryPoint = "DocumentPropertiesW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int DocumentProperties(IntPtr hwnd, IntPtr printer, string deviceName, IntPtr devModeOutput, IntPtr devModeInput, int mode);

    /// <summary>
    /// Shows the driver's settings for <paramref name="printerName"/> starting from <paramref name="ticket"/>.
    /// Returns the ticket the user clicked OK on (with all the driver's own settings in it), or null if they cancelled.
    /// </summary>
    public static PrintTicket? Show(Window owner, string printerName, PrintTicket ticket)
    {
        using var converter = new PrintTicketConverter(printerName, PrintTicketConverter.MaxPrintSchemaVersion);
        var devModeIn = converter.ConvertPrintTicketToDevMode(ticket, BaseDevModeType.UserDefault);

        if (!OpenPrinter(printerName, out var printer, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
        var input = IntPtr.Zero;
        var output = IntPtr.Zero;
        try
        {
            var hwnd = new WindowInteropHelper(owner).Handle;
            var size = DocumentProperties(hwnd, printer, printerName, IntPtr.Zero, IntPtr.Zero, 0);
            if (size <= 0) throw new Win32Exception(Marshal.GetLastWin32Error());

            input = Marshal.AllocHGlobal(Math.Max(size, devModeIn.Length));
            Marshal.Copy(devModeIn, 0, input, devModeIn.Length);
            output = Marshal.AllocHGlobal(Math.Max(size, devModeIn.Length));

            var result = DocumentProperties(hwnd, printer, printerName, output, input, DM_IN_BUFFER | DM_IN_PROMPT | DM_OUT_BUFFER);
            if (result != IDOK) return null;

            // DEVMODEW: dmSize at byte 68, dmDriverExtra at byte 70; the whole thing is their sum.
            var length = (ushort)Marshal.ReadInt16(output, 68) + (ushort)Marshal.ReadInt16(output, 70);
            var devModeOut = new byte[length];
            Marshal.Copy(output, devModeOut, 0, length);
            return converter.ConvertDevModeToPrintTicket(devModeOut, PrintTicketScope.JobScope);
        }
        finally
        {
            if (input != IntPtr.Zero) Marshal.FreeHGlobal(input);
            if (output != IntPtr.Zero) Marshal.FreeHGlobal(output);
            ClosePrinter(printer);
        }
    }
}
