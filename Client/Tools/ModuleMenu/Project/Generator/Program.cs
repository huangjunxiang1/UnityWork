using System;
using System.Text;
using Shit.Editor.Templates;

namespace UnityWork.ModuleMenu
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            try
            {
                if (args.Length != 2)
                    throw new ArgumentException("请输入目标文件夹和模块名。");
                Console.WriteLine(args[0] == "--complete" ? ModuleCreator.Complete(args[1]) : ModuleCreator.Create(args[0], args[1]));
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
        }
    }
}
