namespace GameTrainer.WinForms;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        ApplicationConfiguration.Initialize();
        string? testGamePath = global::GameTrainer.Program.GetExpectedTestGamePath("GameTrainer.WinForms", "net10.0");
        if (testGamePath is null)
        {
            MessageBox.Show("無法確認本機 TestGame 的建置路徑。請從方案建置輸出啟動 GameTrainer。",
                "GameTrainer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        Application.Run(new TrainerForm(testGamePath));
        return 0;
    }
}
