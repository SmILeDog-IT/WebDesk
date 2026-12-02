using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

internal sealed class SiteEntry
{
    internal readonly Guid Id;
    internal readonly string Name;
    internal readonly Uri Address;

    internal SiteEntry(Guid id, string name, Uri address)
    {
        Id = id;
        Name = name;
        Address = address;
    }
}

internal sealed class SiteGroup
{
    internal const string DefaultName = "默认分组";
    internal readonly Guid Id;
    internal string Name;
    internal readonly List<SiteEntry> Sites;

    internal SiteGroup(Guid id, string name, IEnumerable<SiteEntry> sites)
    {
        Id = id;
        Name = name;
        Sites = new List<SiteEntry>(sites);
    }

    internal SiteGroup(string name) : this(Guid.NewGuid(), name, new SiteEntry[0])
    {
    }

    public override string ToString()
    {
        return Name;
    }
}

internal sealed class WebsiteCatalog
{
    private readonly string file;
    private readonly string legacyFile;
    private readonly string selectionFile;

    internal WebsiteCatalog(string folder)
    {
        file = Path.Combine(folder, "websites.xml");
        legacyFile = Path.Combine(folder, "websites.txt");
        selectionFile = Path.Combine(folder, "last-group.txt");
    }

    internal List<SiteGroup> Load()
    {
        if (!File.Exists(file))
        {
            var group = new SiteGroup(SiteGroup.DefaultName);
            if (File.Exists(legacyFile))
            {
                foreach (Uri address in ParseLines(File.ReadAllLines(legacyFile)))
                {
                    group.Sites.Add(new SiteEntry(Guid.NewGuid(), "", address));
                }
            }
            return new List<SiteGroup> { group };
        }

        var root = XDocument.Load(file).Root;
        if (root == null || root.Name != "websites")
        {
            throw new InvalidDataException("网址配置的格式不正确。");
        }

        var result = new List<SiteGroup>();
        var ids = new HashSet<Guid>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement element in root.Elements("group"))
        {
            Guid groupId = ReadId(element, ids);
            string name = ((string)element.Attribute("name") ?? "").Trim();
            if (name.Length == 0 || !names.Add(name))
            {
                throw new InvalidDataException("分组名称为空或重复。");
            }
            var group = new SiteGroup(groupId, name, new SiteEntry[0]);
            var seenAddresses = new HashSet<string>(StringComparer.Ordinal);
            foreach (XElement site in element.Elements("site"))
            {
                Guid siteId = ReadId(site, ids);
                Uri address = ParseAddress((string)site.Attribute("url") ?? "");
                if (!seenAddresses.Add(address.AbsoluteUri))
                {
                    throw new InvalidDataException("分组「" + name + "」中有重复网址。");
                }
                group.Sites.Add(new SiteEntry(siteId, (string)site.Attribute("name") ?? "", address));
            }
            result.Add(group);
        }
        return result;
    }

    private static Guid ReadId(XElement element, HashSet<Guid> ids)
    {
        Guid id;
        if (!Guid.TryParse((string)element.Attribute("id"), out id) || id == Guid.Empty || !ids.Add(id))
        {
            throw new InvalidDataException("网址配置中有无效或重复的标识。");
        }
        return id;
    }

    internal void Save(List<SiteGroup> groups)
    {
        var document = new XDocument(new XElement("websites", groups.Select(group =>
            new XElement("group", new XAttribute("id", group.Id), new XAttribute("name", group.Name),
                group.Sites.Select(site => new XElement("site", new XAttribute("id", site.Id),
                    new XAttribute("name", site.Name), new XAttribute("url", site.Address.AbsoluteUri)))))));
        WriteAtomically(file, document.Save);
    }

    internal Guid? LoadSelectedGroup()
    {
        Guid id;
        if (File.Exists(selectionFile) && Guid.TryParse(File.ReadAllText(selectionFile), out id)) return id;
        return null;
    }

    internal void SaveSelectedGroup(Guid id)
    {
        WriteAtomically(selectionFile, path => File.WriteAllText(path, id.ToString("D")));
    }

    private static void WriteAtomically(string destination, Action<string> write)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        string draft = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            write(draft);
            if (File.Exists(destination)) File.Replace(draft, destination, null);
            else File.Move(draft, destination);
        }
        finally
        {
            if (File.Exists(draft)) File.Delete(draft);
        }
    }

    internal static Uri ParseAddress(string input)
    {
        string text = input.Trim();
        if (!text.Contains("://")) text = "https://" + text;
        Uri uri;
        if (text.Any(char.IsWhiteSpace) || text.Contains("\\") ||
            !Uri.TryCreate(text, UriKind.Absolute, out uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            uri.Host.Length == 0 || uri.UserInfo.Length > 0)
        {
            throw new FormatException("请填写有效的 HTTP 或 HTTPS 网址。");
        }
        return uri;
    }

    internal static IEnumerable<Uri> ParseLines(string[] lines)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < lines.Length; index++)
        {
            if (string.IsNullOrWhiteSpace(lines[index])) continue;
            Uri address;
            try
            {
                address = ParseAddress(lines[index]);
            }
            catch (FormatException error)
            {
                throw new FormatException("第 " + (index + 1) + " 行：" + error.Message, error);
            }
            if (seen.Add(address.AbsoluteUri)) yield return address;
        }
    }
}
