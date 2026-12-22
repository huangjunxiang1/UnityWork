using System;

class Program
{
    static void Main(string[] args)
    {
        string type = Environment.GetEnvironmentVariable(nameof(type));
        string excelPath = Environment.GetEnvironmentVariable(nameof(excelPath));
        ArgumentException.ThrowIfNullOrWhiteSpace(excelPath);

        if (type == "ExcelToLanguage")
        {
            string assetsPath = Environment.GetEnvironmentVariable(nameof(assetsPath));
            ArgumentException.ThrowIfNullOrWhiteSpace(assetsPath);
            LubanTabToLanguage.Excute(excelPath, assetsPath);
        }
        else if (type == "CombineLanguage")
        {
            CombineLanguage.Excute(excelPath);
        }

        Console.WriteLine("生成成功");
        Console.WriteLine();
    }
}
