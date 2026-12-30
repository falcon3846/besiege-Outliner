using System;
using System.Collections.Generic;
using System.Text;

namespace OutlinerSpace
{
    public class OutlinerFolderData
    {
        public string Id;
        public string Name;
        public bool IsExpanded = true;
    }

    public class OutlinerGroupData
    {
        public string Id;
        public string Name;
        public List<Guid> BlockGuids = new List<Guid>();

        // 実行時専用（IsVirtual は保存対象外）
        public bool IsExpanded = true;
        public bool IsVirtual = false;
    }

    public class OutlinerChildRef
    {
        public bool IsFolder;
        public string FolderId;
        public Guid BlockGuid;
    }

    public class OutlinerMachineData
    {
        public int Version = 1;
        public string MachineName = "";
        public Guid CoreGuid = Guid.Empty;

        public List<OutlinerFolderData> Folders = new List<OutlinerFolderData>();
        public Dictionary<string, List<OutlinerChildRef>> ChildrenByParent =
            new Dictionary<string, List<OutlinerChildRef>>();
        public List<OutlinerGroupData> Groups = new List<OutlinerGroupData>();

        public void AddChildFolder(string parentId, string childFolderId)
        {
            OutlinerChildRef item = new OutlinerChildRef();
            item.IsFolder = true;
            item.FolderId = childFolderId;
            GetOrCreateChildren(parentId).Add(item);
        }

        public void AddChildBlock(string parentId, Guid blockGuid)
        {
            OutlinerChildRef item = new OutlinerChildRef();
            item.IsFolder = false;
            item.BlockGuid = blockGuid;
            GetOrCreateChildren(parentId).Add(item);
        }

        public List<OutlinerChildRef> GetOrCreateChildren(string parentId)
        {
            string key = (parentId != null) ? parentId : "";
            List<OutlinerChildRef> list;
            if (!ChildrenByParent.TryGetValue(key, out list))
            {
                list = new List<OutlinerChildRef>();
                ChildrenByParent.Add(key, list);
            }
            return list;
        }

        public string Serialize()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("VERSION|" + Version);
            sb.AppendLine("MACHINE|" + Escape(MachineName));
            sb.AppendLine("COREGUID|" + CoreGuid.ToString());

            for (int i = 0; i < Folders.Count; i++)
            {
                OutlinerFolderData f = Folders[i];
                if (f == null) continue;
                sb.AppendLine(
                    "FOLDER|" + Escape(f.Id) + "|" + Escape(f.Name) + "|" +
                    (f.IsExpanded ? "1" : "0")
                );
            }

            foreach (KeyValuePair<string, List<OutlinerChildRef>> pair in ChildrenByParent)
            {
                string parentId = Escape(pair.Key);
                List<OutlinerChildRef> items = pair.Value;
                if (items == null) continue;

                for (int i = 0; i < items.Count; i++)
                {
                    OutlinerChildRef c = items[i];
                    if (c == null) continue;
                    if (c.IsFolder)
                    {
                        sb.AppendLine("ITEM|" + parentId + "|F|" + Escape(c.FolderId));
                    }
                    else
                    {
                        sb.AppendLine("ITEM|" + parentId + "|B|" + c.BlockGuid.ToString());
                    }
                }
            }

            for (int i = 0; i < Groups.Count; i++)
            {
                OutlinerGroupData g = Groups[i];
                if (g == null || g.IsVirtual) continue;

                sb.AppendLine(
                    "GROUP|" + Escape(g.Id) + "|" + Escape(g.Name) + "|" +
                    (g.IsExpanded ? "1" : "0")
                );
                for (int j = 0; j < g.BlockGuids.Count; j++)
                {
                    sb.AppendLine("GMEMBER|" + Escape(g.Id) + "|" + g.BlockGuids[j].ToString());
                }
            }

            return sb.ToString();
        }

        public static OutlinerMachineData Deserialize(string rawText)
        {
            OutlinerMachineData data = new OutlinerMachineData();
            if (string.IsNullOrEmpty(rawText)) return data;

            Dictionary<string, OutlinerGroupData> groupMap = new Dictionary<string, OutlinerGroupData>();
            string[] lines = rawText.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < lines.Length; i++)
            {
                string[] cols = lines[i].Split('|');
                if (cols.Length < 2) continue;

                string tag = cols[0];
                if (tag == "VERSION")
                {
                    int v;
                    if (int.TryParse(cols[1], out v)) data.Version = v;
                }
                else if (tag == "MACHINE")
                {
                    data.MachineName = Unescape(cols[1]);
                }
                else if (tag == "COREGUID")
                {
                    Guid cg;
                    if (TryParseGuid(cols[1], out cg)) data.CoreGuid = cg;
                }
                else if (tag == "FOLDER" && cols.Length >= 4)
                {
                    OutlinerFolderData f = new OutlinerFolderData();
                    f.Id = Unescape(cols[1]);
                    f.Name = Unescape(cols[2]);
                    f.IsExpanded = (cols[3] == "1");
                    data.Folders.Add(f);
                }
                else if (tag == "ITEM" && cols.Length >= 4)
                {
                    string parentId = Unescape(cols[1]);
                    string kind = cols[2];
                    if (kind == "F")
                    {
                        data.AddChildFolder(parentId, Unescape(cols[3]));
                    }
                    else if (kind == "B")
                    {
                        Guid g;
                        if (TryParseGuid(cols[3], out g))
                        {
                            data.AddChildBlock(parentId, g);
                        }
                    }
                }
                else if (tag == "GROUP" && cols.Length >= 3)
                {
                    OutlinerGroupData g = new OutlinerGroupData();
                    g.Id = Unescape(cols[1]);
                    g.Name = Unescape(cols[2]);
                    if (cols.Length >= 4)
                    {
                        g.IsExpanded = (cols[3] == "1");
                    }
                    data.Groups.Add(g);
                    if (!groupMap.ContainsKey(g.Id))
                    {
                        groupMap.Add(g.Id, g);
                    }
                }
                else if (tag == "GMEMBER" && cols.Length >= 3)
                {
                    string groupId = Unescape(cols[1]);
                    OutlinerGroupData g;
                    Guid blockGuid;
                    if (groupMap.TryGetValue(groupId, out g) && TryParseGuid(cols[2], out blockGuid))
                    {
                        if (!g.BlockGuids.Contains(blockGuid))
                        {
                            g.BlockGuids.Add(blockGuid);
                        }
                    }
                }
            }

            return data;
        }

        private static bool TryParseGuid(string text, out Guid result)
        {
            try
            {
                result = new Guid(text);
                return true;
            }
            catch
            {
                result = Guid.Empty;
                return false;
            }
        }

        private static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("%", "%25").Replace("|", "%7C").Replace("\r", "").Replace("\n", "");
        }

        private static string Unescape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("%7C", "|").Replace("%25", "%");
        }
    }
}