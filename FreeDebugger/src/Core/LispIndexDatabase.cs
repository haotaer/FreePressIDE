using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Text;

namespace FreePress.LispDebugger.Core
{
    /// <summary>
    /// 单个 .lsp 文件在索引库里的元数据，用于判断“文件是否变化过”。
    /// </summary>
    public sealed class LispFileIndexMeta
    {
        public string Path;
        public long LastWriteTicks;   // File.GetLastWriteTimeUtc().Ticks
        public long Size;             // 文件字节数
        public string Hash;           // 内容哈希（SHA-1 十六进制小写）
    }

    /// <summary>
    /// 用户函数索引的 SQLite 持久化层。
    /// 表结构参照 FreePress.sql（SQLite 单文件）风格：
    ///   FileMeta  —— 每个已索引源文件的最新状态（mtime/size/hash），用于增量判断
    ///   FunctionDef —— 从该文件提取出的 defun 定义
    /// 启动时先读库（快），只对“文件变化过”的条目重新解析后写回，实现增量更新。
    /// </summary>
    public sealed class LispIndexDatabase : IDisposable
    {
        /// <summary>索引库默认文件名。</summary>
        public const string DefaultFileName = "FreePressLispIndex.db";

        private readonly string _dbPath;
        private readonly object _sync = new object();

        public LispIndexDatabase(string dbPath)
        {
            if (string.IsNullOrEmpty(dbPath))
            {
                throw new ArgumentNullException("dbPath");
            }
            _dbPath = dbPath;
            InitializeSchema();
        }

        public string DatabasePath
        {
            get { return _dbPath; }
        }

        private void InitializeSchema()
        {
            string dir = Path.GetDirectoryName(_dbPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            lock (_sync)
            {
                using (SQLiteConnection c = OpenConnection())
                using (SQLiteCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText =
                        "CREATE TABLE IF NOT EXISTS FileMeta (" +
                        "  path  TEXT PRIMARY KEY," +
                        "  mtime INTEGER NOT NULL DEFAULT 0," +
                        "  size  INTEGER NOT NULL DEFAULT 0," +
                        "  hash  TEXT NOT NULL DEFAULT ''" +
                        ");" +
                        "CREATE TABLE IF NOT EXISTS FunctionDef (" +
                        "  id         INTEGER PRIMARY KEY AUTOINCREMENT," +
                        "  path       TEXT NOT NULL," +
                        "  name       TEXT NOT NULL," +
                        "  line       INTEGER NOT NULL DEFAULT 0," +
                        "  col        INTEGER NOT NULL DEFAULT 0," +
                        "  endLine    INTEGER NOT NULL DEFAULT 0," +
                        "  isCommand  INTEGER NOT NULL DEFAULT 0," +
                        "  signature  TEXT NOT NULL DEFAULT ''," +
                        "  parameters TEXT NOT NULL DEFAULT ''," +
                        "  locals     TEXT NOT NULL DEFAULT ''" +
                        ");" +
                        "CREATE INDEX IF NOT EXISTS idx_func_name ON FunctionDef(name);" +
                        "CREATE INDEX IF NOT EXISTS idx_func_path ON FunctionDef(path);";
                    cmd.ExecuteNonQuery();
                }
            }
        }

        private SQLiteConnection OpenConnection()
        {
            SQLiteConnection conn = new SQLiteConnection("Data Source=" + _dbPath + ";Version=3;Pooling=False");
            conn.Open();
            return conn;
        }

        /// <summary>读取全部文件元数据（path -> meta）。</summary>
        public Dictionary<string, LispFileIndexMeta> LoadAllMeta()
        {
            Dictionary<string, LispFileIndexMeta> result =
                new Dictionary<string, LispFileIndexMeta>(StringComparer.OrdinalIgnoreCase);

            lock (_sync)
            {
                using (SQLiteConnection c = OpenConnection())
                using (SQLiteCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText = "SELECT path,mtime,size,hash FROM FileMeta;";
                    using (SQLiteDataReader r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            LispFileIndexMeta meta = new LispFileIndexMeta();
                            meta.Path = r.GetString(0);
                            meta.LastWriteTicks = r.GetInt64(1);
                            meta.Size = r.GetInt64(2);
                            meta.Hash = r.GetString(3);
                            result[meta.Path] = meta;
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// 按路径读取函数定义。为每个请求路径都返回一个条目（可能为空列表），
        /// 以便调用方能区分“路径已索引但无函数”和“路径未索引”。只返回库里有元数据
        /// （FileMeta）的路径。
        /// </summary>
        public Dictionary<string, List<LispFunctionDefinition>> LoadDefinitions(ICollection<string> paths)
        {
            Dictionary<string, List<LispFunctionDefinition>> result =
                new Dictionary<string, List<LispFunctionDefinition>>(StringComparer.OrdinalIgnoreCase);
            if (paths == null || paths.Count == 0)
            {
                return result;
            }

            // 预置空列表：路径存在但无函数定义（如空文件/无 defun）也返回，避免被误判为缓存缺失。
            foreach (string p in paths)
            {
                if (!string.IsNullOrEmpty(p))
                {
                    result[p] = new List<LispFunctionDefinition>();
                }
            }

            lock (_sync)
            {
                using (SQLiteConnection c = OpenConnection())
                using (SQLiteCommand cmd = c.CreateCommand())
                {
                    // 参数化 IN 查询；一次性把需要的定义都取出来。
                    StringBuilder sb = new StringBuilder();
                    sb.Append("SELECT path,name,line,col,endLine,isCommand,signature,parameters,locals ");
                    sb.Append("FROM FunctionDef WHERE path IN (");
                    SQLiteParameter[] ps = new SQLiteParameter[paths.Count];
                    int i = 0;
                    foreach (string p in paths)
                    {
                        if (i > 0)
                        {
                            sb.Append(',');
                        }
                        string token = "@p" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        sb.Append(token);
                        ps[i] = new SQLiteParameter(token, p);
                        i++;
                    }
                    sb.Append(");");
                    cmd.CommandText = sb.ToString();
                    cmd.Parameters.AddRange(ps);

                    using (SQLiteDataReader r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            string path = r.GetString(0);
                            List<LispFunctionDefinition> list;
                            if (!result.TryGetValue(path, out list))
                            {
                                list = new List<LispFunctionDefinition>();
                                result[path] = list;
                            }

                            LispFunctionDefinition def = new LispFunctionDefinition();
                            def.Name = r.GetString(1);
                            def.FilePath = path;
                            def.Line = r.GetInt32(2);
                            def.Column = r.GetInt32(3);
                            def.EndLine = r.GetInt32(4);
                            def.IsCommand = r.GetInt32(5) != 0;
                            def.Signature = r.GetString(6);
                            def.Parameters.AddRange(SplitList(r.GetString(7)));
                            def.Locals.AddRange(SplitList(r.GetString(8)));
                            list.Add(def);
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>保存（或更新）一个文件的元数据与函数定义。事务内完成，原子替换。</summary>
        public void SaveFile(string path, LispFileIndexMeta meta, IList<LispFunctionDefinition> definitions)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            lock (_sync)
            {
                using (SQLiteConnection c = OpenConnection())
                using (SQLiteTransaction tx = c.BeginTransaction())
                {
                    using (SQLiteCommand upsert = c.CreateCommand())
                    {
                        upsert.CommandText =
                            "INSERT OR REPLACE INTO FileMeta(path,mtime,size,hash) VALUES(@path,@mtime,@size,@hash);";
                        upsert.Parameters.AddWithValue("@path", path);
                        upsert.Parameters.AddWithValue("@mtime", meta == null ? 0L : meta.LastWriteTicks);
                        upsert.Parameters.AddWithValue("@size", meta == null ? 0L : meta.Size);
                        upsert.Parameters.AddWithValue("@hash", meta == null ? string.Empty : (meta.Hash ?? string.Empty));
                        upsert.ExecuteNonQuery();
                    }

                    using (SQLiteCommand del = c.CreateCommand())
                    {
                        del.CommandText = "DELETE FROM FunctionDef WHERE path=@path;";
                        del.Parameters.AddWithValue("@path", path);
                        del.ExecuteNonQuery();
                    }

                    if (definitions != null)
                    {
                        using (SQLiteCommand ins = c.CreateCommand())
                        {
                            ins.CommandText =
                                "INSERT INTO FunctionDef(path,name,line,col,endLine,isCommand,signature,parameters,locals) " +
                                "VALUES(@path,@name,@line,@col,@endLine,@isCommand,@signature,@parameters,@locals);";
                            SQLiteParameter ppath = ins.Parameters.Add("@path", System.Data.DbType.String);
                            SQLiteParameter pname = ins.Parameters.Add("@name", System.Data.DbType.String);
                            SQLiteParameter pline = ins.Parameters.Add("@line", System.Data.DbType.Int32);
                            SQLiteParameter pcol = ins.Parameters.Add("@col", System.Data.DbType.Int32);
                            SQLiteParameter pend = ins.Parameters.Add("@endLine", System.Data.DbType.Int32);
                            SQLiteParameter pisC = ins.Parameters.Add("@isCommand", System.Data.DbType.Int32);
                            SQLiteParameter psig = ins.Parameters.Add("@signature", System.Data.DbType.String);
                            SQLiteParameter ppar = ins.Parameters.Add("@parameters", System.Data.DbType.String);
                            SQLiteParameter ploc = ins.Parameters.Add("@locals", System.Data.DbType.String);

                            for (int i = 0; i < definitions.Count; i++)
                            {
                                LispFunctionDefinition d = definitions[i];
                                ppath.Value = path;
                                pname.Value = d.Name ?? string.Empty;
                                pline.Value = d.Line;
                                pcol.Value = d.Column;
                                pend.Value = d.EndLine;
                                pisC.Value = d.IsCommand ? 1 : 0;
                                psig.Value = d.Signature ?? string.Empty;
                                ppar.Value = JoinList(d.Parameters);
                                ploc.Value = JoinList(d.Locals);
                                ins.ExecuteNonQuery();
                            }
                        }
                    }

                    tx.Commit();
                }
            }
        }

        /// <summary>从库里删除一个文件（源文件已被移除时调用）。</summary>
        public void RemoveFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            lock (_sync)
            {
                using (SQLiteConnection c = OpenConnection())
                using (SQLiteCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText = "DELETE FROM FunctionDef WHERE path=@path; DELETE FROM FileMeta WHERE path=@path;";
                    cmd.Parameters.AddWithValue("@path", path);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        /// <summary>统计信息（供诊断/报告）。</summary>
        public LispIndexStats GetStats()
        {
            LispIndexStats s = new LispIndexStats();
            lock (_sync)
            {
                using (SQLiteConnection c = OpenConnection())
                using (SQLiteCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM FileMeta;";
                    s.FileCount = Convert.ToInt32(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
                    cmd.CommandText = "SELECT COUNT(*) FROM FunctionDef;";
                    s.DefinitionCount = Convert.ToInt32(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            return s;
        }

        public void Dispose()
        {
            // 每次操作都是独立的连接，Dispose 无需持有连接；此处保持接口一致。
        }

        internal static string JoinList(IList<string> values)
        {
            if (values == null || values.Count == 0)
            {
                return string.Empty;
            }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append('\u001F'); // Unit Separator
                }
                sb.Append(values[i]);
            }
            return sb.ToString();
        }

        internal static List<string> SplitList(string value)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(value))
            {
                return result;
            }
            string[] parts = value.Split('\u001F');
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length > 0)
                {
                    result.Add(parts[i]);
                }
            }
            return result;
        }
    }

    /// <summary>索引库统计信息。</summary>
    public sealed class LispIndexStats
    {
        public int FileCount { get; set; }
        public int DefinitionCount { get; set; }
    }
}
