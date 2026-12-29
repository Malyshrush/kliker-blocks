namespace KlikerBlocks;

internal static class AutomationSmoke
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("Kliker-test-");
        try
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            BlockNode Node(string kind, params string[] args)
            {
                var node = BlockCatalog.Create(kind, 0, 0);
                for (int i = 0; i < args.Length; i += 2)
                {
                    if (!node.Values.ContainsKey(args[i])) throw new Exception(kind + " " + args[i]);
                    node.Values[args[i]] = args[i + 1];
                }
                return node;
            }
            void Test(string expected, params BlockNode[] nodes)
            {
                var start = Node("Start");
                start.Links["Далее"] = nodes[0].Id;
                for (int i = 0; i + 1 < nodes.Length; i++)
                    if (nodes[i].Links.ContainsKey("Далее") && nodes[i].Links["Далее"] == null)
                        nodes[i].Links["Далее"] = nodes[i+1].Id;
                var log = new List<string>();
                new Runner(new ProjectModel { Nodes = [start, .. nodes] }, log.Add, (_, _) => { }, folder.FullName)
                    .RunAsync(stop.Token).GetAwaiter().GetResult();
                if (!log.Any(line => line.Contains("PASS-" + expected + "!")))
                    throw new Exception("Failed " + nodes[0].Kind + ": " + expected);
            }
            BlockNode Show(string value = "${result}") => Node("Log", "Text", "PASS-" + value + "!");
            void Port(BlockNode n, string port)
            {
                var end = Show("ok");
                n.Links[port] = end.Id;
                Test("ok", n, end);
            }

            var endNode = Node("BranchEnd");
            var group = Node("TryGroup");
            var invalid = Node("PathDetails", "Path","missing", "Action","Размер в байтах");
            var handled = Show("handled");
            group.Links["Тело"] = invalid.Id;
            group.Links["Ошибка"] = handled.Id;
            group.Links["Далее"] = endNode.Id;
            invalid.Links["Далее"] = endNode.Id;
            Test("handled", group, invalid, handled, endNode);
            Test("ABC ABC", Node("TextTransform", "Action", "Верхний регистр"), Show());
            Test("2", Node("RegexAll"), Show());
            Test("abc", Node("RegexAll"), Node("ListTools","Action","Уникальные"),
                Node("ListTools","Action","Соединить строки"), Show());
            Test("2", Node("JsonEdit","Action","В массив","Json","[1,3]"), Node("ListTools","Action","Среднее"), Show());
            Test("2024-02-29", Node("DateTools","Action","Добавить дни","Time","2024-02-28","Format","yyyy-MM-dd"), Show());
            Test("0", Node("TimerTools","Action","Обратный отсчёт","Duration","10"), Show());
            Port(Node("Chance","Percent","0"),"Нет");
            Port(Node("RunGate"),"Да");
            Port(Node("IfProcess","Process",System.Diagnostics.Process.GetCurrentProcess().ProcessName),"Да");
            Test("ok", Node("WindowsInfo","Action","Загрузка ЦП"), Show("ok"));
            Test("ok", Node("WindowsInfo","Action","Память доступна"), Show("ok"));
            Test("ok", Node("WindowsInfo","Action","Мониторы"), Show("ok"));
            var each = Node("ForEachItem");
            var next = Node("ContinueLoop");
            each.Links["Тело"] = next.Id;
            var done = Show("${i}-${item}");
            each.Links["Далее"] = done.Id;
            Test("2-c", Node("StringSplit","Text","a,b,c","Array","data"), each, next, done);
            var until = Node("RepeatUntil");
            var plus = Node("MathVariable","Name","counter","Operand","1");
            var inner = Node("Repeat");
            var exit = Node("BreakLoop");
            var endBody = Node("BranchEnd");
            var result = Show("${counter}");
            until.Links["Тело"] = inner.Id;
            inner.Links["Тело"] = exit.Id;
            inner.Links["Далее"] = plus.Id;
            until.Links["Далее"] = result.Id;
            Test("5", Node("SetVariable","Name","counter","Value","0"), until, inner, exit, plus, endBody, result);
            string FileAt(string filename) => Path.Combine(folder.FullName, filename);
            File.WriteAllText(FileAt("a.txt"), "abc");
            File.WriteAllText(FileAt("b.txt"), "abc");
            Test("6", Node("PathDetails","Action","Размер в байтах"), Show());
            Port(Node("CompareFiles","Path","a.txt","Destination","b.txt"),"Да");
            Test("1", Node("ScanFolder","Action","Дубликаты"), Show());
            Test("ok", Node("FileBatch","Action","Переименовать"), Show("ok"));
            if (!File.Exists(FileAt("a.txt")) || File.Exists(FileAt("file_1.txt"))) throw new Exception("Preview renamed files.");
            Test("ok", Node("FileBatch","Action","Синхронизация","Mode","Выполнить"), Show("ok"));
            if (File.ReadAllText(FileAt("backup/a.txt")) != "abc") throw new Exception("Sync");
            File.WriteAllText(FileAt("a.txt"), "changed");
            Test("ok", Node("FileBatch","Action","Синхронизация","Mode","Выполнить"), Show("ok"));
            if (File.ReadAllText(FileAt("backup/a.txt")) != "abc") throw new Exception("Sync overwrote file.");
            Port(Node("WaitSystem","Action","Запись завершена","Path","a.txt"), "Событие");
            Port(Node("WaitSystem","Action","Файл появился","Path","missing","TimeoutMs","100"), "Таймаут");
            Test("ok", Node("FileBatch","Action","Переименовать","Mode","Выполнить"), Show("ok"));
            if (!File.Exists(FileAt("file_1.txt"))) throw new Exception("Rename");
        }
        finally { folder.Delete(true); }
    }
}
