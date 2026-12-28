using System.Text.Json;
namespace TowerDefence;
internal sealed record CrateEntry(string Id,int Count);
internal sealed record DropPack(string NameRu,int Price,string Icon,bool RandomLoadout,int UniformCount,CrateEntry[]? Items);
internal sealed record SupplyProduct(string Id,int Price,string NameRu);
internal sealed record Supplies(SupplyProduct[] Items);
internal sealed record Hire(string NameRu,string Nickname,int Price,string PmcRole,string Role,string Difficulty,float HealthMultiplier,Dictionary<string,JsonElement> Equipment, Dictionary<string,string> Clothing,bool Heavy=false,bool Escort=false);

internal static class CargoPlan
{
    // Price of 60 rounds. Integer fifths keep both modifiers exact until the final division.
    internal static int AmmoPrice(int penetration,int damage,float speed)
    {
        if(penetration<0 || damage<0) throw new ArgumentOutOfRangeException();
        long fifths=15L*penetration+damage;
        long speedFactor=speed is >0 and <343 ? 4 : 5;
        long armorFactor=penetration>49 ? 3 : 2;
        return checked((int)(fifths*speedFactor*armorFactor/50));
    }
    internal static readonly Hire BlackDivision=new("Black Div.","Black Div.",800,"blackDivision",
        "blackDivision","hard",1,new(),new(),Escort:true);
    internal static bool InEscortRange(float distance)=>distance is >=5 and <=10;
    internal static Hire Defender(string file)
    {
        var model=Read<Hire>($"Bots/Defenders/{file}.json");
        return model with { Heavy=file=="Heavy", HealthMultiplier=model.HealthMultiplier*(file=="Heavy"?2:1) };
    }
    internal static readonly string[] HeavyArmor=["5b44cd8b86f774503d30cba2","545cdb794bdc2d3a198b456a"];
    internal static readonly (string helmet,string visor)[] HeavyHelmets=[
        ("5f60c74e3b85f6263c145586","5f60c85b58eff926626a60f7"),
        ("5aa7e276e5b5b000171d0647","5aa7e373e5b5b000137b76f0"),
        ("5c091a4e0db834001d5addc8","5c0919b50db834001b7ce3b9")];
    internal const string HeavyRig="592c2d1a86f7746dbe2af32a";
    internal static readonly string[] PlateSlots=["Front_plate","Back_plate","Left_side_plate","Right_side_plate"];

    internal static int Surcharge(int capacity)=>capacity switch
    {
        <=0=>throw new ArgumentOutOfRangeException(nameof(capacity)),
        <=30=>20, <=60=>40, _=>60
    };
    internal static int LoadedPrice(int price60,int capacity)=>
        checked((int)(((long)price60*capacity)/60)+Surcharge(capacity));

    // The existing catalog has no category field.
    internal static int Category(string id)=>id switch
    {
        "5448fee04bdc2dbc018b4567" or "590c5d4b86f774784e1b9c45"=>2,
        "5710c24ad2720bc3458b45a3" or "5a2a57cfc4a2826c6e06d44a" or "5448be9a4bdc2dfd2f8b456a"
        or "617fd91e5539a84ec44ce155" or "618a431df1eb8e24b8741deb"=>3,
        _=>1
    };

    internal const string Rig="6ae864717886424b15086333", Bag="5448e53e4bdc2d60728b4567",
        Armor="5448e54d4bdc2dcc718b4568", Head="6ae86466726040b858086332",
        Kit="5448f39d4bdc2d0a728b4568", Treatment="5448f3ac4bdc2dce718b4569",
        Injector="5448f3a64bdc2d60728b456a";
    internal static Dictionary<string,string> ItemNames(string file)
    {
        using var doc=JsonDocument.Parse(File.ReadAllBytes(file));
        return doc.RootElement.EnumerateObject()
            .Where(p=>p.Name.Length==29 && p.Name.EndsWith(" Name",StringComparison.Ordinal)
                && p.Value.ValueKind==JsonValueKind.String && !string.IsNullOrWhiteSpace(p.Value.GetString()))
            .ToDictionary(p=>p.Name[..24],p=>p.Value.GetString()!);
    }

    internal static T Read<T>(string file) => JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(
        Path.GetDirectoryName(typeof(CargoPlan).Assembly.Location)!,"Assets",file)),JsonSerializerOptions.Web)
        ?? throw new InvalidDataException(file);

    internal const string Insert="65649eb40bf0ed77b8044453", AmmoPack="543be5cb4bdc2deb348b4568";
    internal static bool IsAramid(string name)=>name.Contains("арамид",StringComparison.OrdinalIgnoreCase)
        || name.Contains("aramid",StringComparison.OrdinalIgnoreCase);

    internal static bool Mission(string? parent,string name,bool quest)=>quest ||
        parent=="6a96adbd3d3dd4f0d102a724" ||
        name.Contains("quest",StringComparison.OrdinalIgnoreCase) ||
        name.Contains("_story",StringComparison.OrdinalIgnoreCase);
    internal static bool Twitch(string? parent,string name)=>parent=="6ae87512fecaa8d499032d51" &&
        name.Contains("twitch",StringComparison.OrdinalIgnoreCase);

    // Sample by template weight, removing only failed placements.
    internal static int Fill(IEnumerable<string> templates,int cells,Random rng,Func<string,int> place,ISet<string>? twitch=null)
    {
        if(cells<=0) throw new InvalidDataException("Invalid grid");
        List<string> regular=new(),rare=new();
        foreach(var id in templates.Distinct(StringComparer.Ordinal))
            (twitch?.Contains(id)==true?rare:regular).Add(id);
        int count=0;
        while(cells>0 && regular.Count+rare.Count>0)
        {
            var ids=rare.Count>0 && rng.Next(regular.Count*10+rare.Count)<rare.Count?rare:regular;
            int k=rng.Next(ids.Count);
            int area=place(ids[k]);
            if(area<0 || area>cells) throw new InvalidDataException("Unexpected item size");
            if(area>0) { cells-=area; count++; continue; }
            ids[k]=ids[^1];
            ids.RemoveAt(ids.Count-1);
        }
        if(cells!=0) throw new InvalidDataException($"Не удалось заполнить ящик, свободно клеток {cells}");
        return count;
    }
}
