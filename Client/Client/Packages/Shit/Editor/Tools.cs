using Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;


internal class Tools
{
    [MenuItem("Shit/生成SystemHandle")]
    static void genGroupsCode()
    {
        var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(Tools).Assembly);
        if (package == null) throw new InvalidOperationException("无法定位 Shit 编辑器所在包。");
        string path = Path.Combine(package.resolvedPath, "Runtime", "ECS", "Handle");
        foreach (var item in Directory.GetFiles(path, "*.cs"))
        {
            var fi = new FileInfo(item);
            if (fi.Name.EndsWith("__base.cs")) continue;

            StringBuilder code = new(10000);
            var lines = File.ReadAllLines(item).ToList();
            int begin = lines.FindIndex(t => t.StartsWith("//begin"));
            if (begin == -1) continue;
            int cntBegin = int.Parse(lines[begin].Split('#')[1]) - 1;
            int end = lines.FindIndex(t => t.StartsWith("//end"));
            for (int i = 0; i < begin; i++)
                code.AppendLine(lines[i]);

            for (int cnt = cntBegin; cnt < SSystem.MaxSystemComponentCount; cnt++)
            {
                for (int i = begin + 1; i < end; i++)
                {
                    var s = lines[i];

                    int sIdx = 2;
                    int x = 0, y = -1, tag = -1;
                    string v = string.Empty;
                    x = s.IndexOf('?', x);
                    if (x != -1)
                        y = s.IndexOf('?', x + 1);
                    if (x != -1 && y != -1)
                    {
                        v = s[(x + 1)..y];
                        tag = v.IndexOf('+');
                    }
                    if (tag == -1)
                    {
                        code.AppendLine(s[2..]);
                    }
                    else
                    {
                        while (tag != -1)
                        {
                            var code1 = v[..tag];
                            var code2 = v[(tag + 1)..].Split('#');
                            var replace = code2.Length > 0 ? code2[0].Replace("\\r", "\r\n") : string.Empty;
                            int j_begin = code2.Length > 1 ? int.Parse(code2[1]) : 1;
                            code.Append(s[sIdx..x]);
                            sIdx = y + 1;
                            StringBuilder tmp = new(50);
                            for (int j = j_begin - 1; j < cnt + 1; j++)
                            {
                                if (j > j_begin - 1)
                                    tmp.Append(replace);
                                tmp.Append(code1
                                    .Replace("[T]", "T" + (j > 0 ? j + 1 : ""))
                                    .Replace("[t]", "t" + (j > 0 ? j + 1 : ""))
                                    .Replace("[c]", "c" + (j > 0 ? j + 1 : ""))
                                    .Replace("%", "+")
                                    );
                            }
                            code.Append(tmp);

                            tag = -1;
                            while (x != -1)
                            {
                                x = s.IndexOf('?', y + 1);
                                if (x != -1)
                                    y = s.IndexOf('?', x + 1);
                                else
                                    y = x;
                                if (x != -1 && y != -1)
                                {
                                    v = s[(x + 1)..y];
                                    tag = v.IndexOf('+');
                                    if (tag != -1)
                                    {
                                        break;
                                    }
                                }
                            }
                        }
                        code.AppendLine(s[sIdx..]);
                    }
                }
            }
            File.WriteAllText(Path.Combine(path, "_gen", "gen_" + fi.Name), code.ToString());
        }
        AssetDatabase.Refresh();
    }


}
