using System;
using System.Windows.Forms;

namespace GeoportalTest
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new GeoportalTestForm());
        }
    }
}
