using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;

namespace MPCompat_LfsPlayerPreferences;

// Explicit wire schema. Never deserialize types or XML supplied by another player.
internal static partial class ColonyGizmos
{
    private sealed class Layout
    {
        public Bar Single, Multi;
        public SortedDictionary<string,Bar> Pawns = new(StringComparer.Ordinal);
        public List<string> Enabled;
    }

    // Names mirror the public LFS save fields. Caches, textures and built-in folders stay local.
#pragma warning disable CS0649 // populated through reflection and System.Text.Json
    private sealed class Bar
    {
        public int nextFolder;
        public List<string> hiddenKeys,hiddenLabels,gizmoOrder;
        public List<Folder> folders = new();
    }
    private sealed class Folder
    {
        public string id,name,icon,color,parent;
        public bool noName,colorIcon,cluster,recent,open,hidden;
        public int shows;
        public List<string> keys,labels,copies,copyLabels;
    }
#pragma warning restore CS0649
    private static readonly JsonSerializerOptions Json = new() { IncludeFields=true, MaxDepth=12 };
    private const int MaxBytes=256*1024;
    private static Type nativeBar,nativeFolder,nativePawns,settingsType;
    private static FieldInfo settings, single, multi, pawns, enabled, active;
    private static MethodInfo forget,changed;
    private static (FieldInfo dto,FieldInfo native)[] barFields,folderFields;

    private static void Bind(Assembly assembly)
    {
        Type Find(string name)=>assembly.GetType("UIRethemed.Gizmos."+name,true);
        FieldInfo Field(Type t,string n)=>AccessTools.Field(t,n)??throw new MissingFieldException(t.FullName,n);
        nativeBar=Find("GizmoBar");
        nativeFolder=Find("GizmoFolder");
        nativePawns=Find("PawnBars");
        settingsType=Find("UIRethemedGizmosSettings");
        settings=Field(Find("UIRethemedGizmosMod"),"Settings");
        single=Field(settingsType,"defaultBar");
        multi=Field(settingsType,"multiBar");
        pawns=Field(nativePawns,"bars");
        enabled=Field(nativePawns,"customOn");
        active=Field(nativePawns,"onSet");
        forget=AccessTools.Method(Find("GizmoBars"),"Forget")??throw new MissingMethodException("Forget");
        changed=AccessTools.Method(nativeBar,"Changed")??throw new MissingMethodException("Changed");
        barFields=typeof(Bar).GetFields().Where(x=>x.Name!="folders").Select(x=>(x,Field(nativeBar,x.Name))).ToArray();
        folderFields=typeof(Folder).GetFields().Select(x=>(x,Field(nativeFolder,x.Name))).ToArray();
        foreach(var (dto,native) in barFields.Concat(folderFields))
            if(dto.FieldType!=native.FieldType && !(native.FieldType.IsEnum && dto.Name=="shows"))
                throw new MissingFieldException("LFS field changed: "+dto.Name);
    }
    private static void Copy(object from,object to,(FieldInfo dto,FieldInfo native)[] fields,bool toNative)
    {
        foreach(var (dto,native) in fields)
        {
            var source=toNative?dto:native;
            var target=toNative?native:dto;
            var value=source.GetValue(from);
            if(source.FieldType.IsEnum)value=Convert.ToInt32(value);
            if(target.FieldType.IsEnum)value=Enum.ToObject(target.FieldType,value);
            target.SetValue(to,value);
        }
    }
    private static IList Folders(object bar)=>(IList)AccessTools.Field(nativeBar,"folders").GetValue(bar);
    private static Bar Read(object bar)
    {
        var data=new Bar();
        Copy(bar,data,barFields,false);
        foreach(var folder in Folders(bar))
        {
            var f=new Folder();
            Copy(folder,f,folderFields,false);
            data.folders.Add(f);
        }
        return data;
    }
    // Editors retain folder references across frames, including while a teammate edits a different bar.
    private static object UpdateBar(Bar data,object bar)
    {
        bar??=Activator.CreateInstance(nativeBar);
        var folders=Folders(bar);
        var previous=new Dictionary<string,object>(StringComparer.Ordinal);
        var id=AccessTools.Field(nativeFolder,"id");
        foreach(var folder in folders)
            if(id.GetValue(folder) is string key)previous[key]=folder;
        Copy(data,bar,barFields,true);
        folders.Clear();
        foreach(var f in data.folders)
        {
            if(!previous.TryGetValue(f.id,out var folder))folder=Activator.CreateInstance(nativeFolder);
            Copy(f,folder,folderFields,true);
            folders.Add(folder);
        }
        changed.Invoke(bar,null);
        return bar;
    }
    private static void Require(bool ok)
    {
        if(!ok)throw new InvalidDataException("Invalid or oversized colony gizmo layout.");
    }
    private static bool Text(string x,int limit=512)=>x!=null && x.Length>0 && x.Length<=limit && !x.Contains('\0');
    private static bool Items(List<string> list,bool labels=false)=>list!=null && list.Count<=2048 &&
        list.All(x=>labels?string.IsNullOrEmpty(x)||Text(x,2048):Text(x,1024));
    private static void CheckBar(Bar bar)
    {
        Require(bar!=null && bar.nextFolder is >0 and <10000000 && bar.folders!=null && bar.folders.Count<=256 &&
            Items(bar.hiddenKeys) && Items(bar.hiddenLabels,true) && Items(bar.gizmoOrder));
        var ids=new Dictionary<string,Folder>(StringComparer.Ordinal);
        foreach(var f in bar.folders)
            Require(f!=null && Text(f.id,128) && ids.TryAdd(f.id,f) && f.shows is >=0 and <=2 &&
                Items(f.keys) && Items(f.labels,true) && Items(f.copies) && Items(f.copyLabels,true) &&
                new[]{f.name,f.icon,f.color}.All(s=>string.IsNullOrEmpty(s)||Text(s)));
        foreach(var f in bar.folders)
        {
            int depth=0;
            var node=f;
            while(!string.IsNullOrEmpty(node.parent))
            {
                Require(++depth <= (f.cluster?2:1) && ids.TryGetValue(node.parent,out node) && !node.cluster);
            }
        }
    }
    private static void Validate(Layout data)
    {
        Require(data?.Pawns!=null && data.Pawns.Count<=256 && data.Pawns.Keys.All(x=>Text(x,128)) &&
            data.Enabled!=null && data.Enabled.Count<=data.Pawns.Count && data.Enabled.All(data.Pawns.ContainsKey) &&
            data.Enabled.Distinct().Count()==data.Enabled.Count);
        CheckBar(data.Single);
        CheckBar(data.Multi);
        foreach(var bar in data.Pawns.Values)CheckBar(bar);
    }
    private static string Encode(object instance,object saved)
    {
        var data=new Layout{Single=Read(single.GetValue(instance)),Multi=Read(multi.GetValue(instance)),
            Enabled=(List<string>)enabled.GetValue(saved)};
        foreach(DictionaryEntry pair in (IDictionary)pawns.GetValue(saved))
            data.Pawns.Add((string)pair.Key,Read(pair.Value));
        Validate(data);
        return Compress(data);
    }
    private sealed class BarRecord
    {
        public Bar Bar;
        public bool Enabled;
    }
    private static bool ValidId(string id) => id is "default" or "multi" or "index" ||
        (id!=null && id.StartsWith("pawn.",StringComparison.Ordinal) && Text(id.Substring(5),128) &&
            !id.Contains(':') && !id.Any(char.IsControl));

    private static string EncodeBar(Bar bar,bool enabled=false)
    {
        CheckBar(bar);
        return Compress(new BarRecord{Bar=bar,Enabled=enabled});
    }
    private static (Bar Bar,bool Enabled) DecodeBar(string payload)
    {
        var record=Expand<BarRecord>(payload);
        Require(record!=null);
        CheckBar(record.Bar);
        return (record.Bar,record.Enabled);
    }
    private static void CheckIndex(SortedDictionary<string,bool> entries) =>
        Require(entries!=null && entries.Count<=MaxStoredPawnBars && entries.Keys.All(k=>ValidId("pawn."+k)));
    private static string EncodeIndex(SortedDictionary<string,bool> entries)
    {
        CheckIndex(entries);
        return Compress(entries);
    }
    private static SortedDictionary<string,bool> DecodeIndex(string payload)
    {
        var entries=Expand<Dictionary<string,bool>>(payload);
        Require(entries!=null);
        var sorted=new SortedDictionary<string,bool>(entries,StringComparer.Ordinal);
        CheckIndex(sorted);
        return sorted;
    }
    private static string Compress<T>(T data)
    {
        byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(data,Json);
        Require(bytes.Length<=MaxBytes);
        using var buffer=new MemoryStream();
        using(var compressor=new DeflateStream(buffer,CompressionLevel.Optimal,true))compressor.Write(bytes);
        string payload=Convert.ToBase64String(buffer.ToArray());
        Require(payload.Length<=PreferenceCodec.Limit-32);
        return payload;
    }
    private static T Expand<T>(string payload)
    {
        Require(Text(payload,PreferenceCodec.Limit-32));
        using var input=new MemoryStream(Convert.FromBase64String(payload));
        using var stream=new DeflateStream(input,CompressionMode.Decompress);
        byte[] bytes=new byte[MaxBytes+1];
        int length=stream.ReadAtLeast(bytes,bytes.Length,false);
        Require(length>0 && length<=MaxBytes);
        return JsonSerializer.Deserialize<T>(bytes.AsSpan(0,length),Json);
    }
    private static Layout Decode(string payload)
    {
        var data=Expand<Layout>(payload);
        Validate(data);
        return data;
    }
    private static void Restore(object instance,object saved,string payload)
    {
        var data=Decode(payload);
        var normal=UpdateBar(data.Single,single.GetValue(instance));
        var group=UpdateBar(data.Multi,multi.GetValue(instance));
        var old=(IDictionary)pawns.GetValue(saved);
        var dict=(IDictionary)Activator.CreateInstance(pawns.FieldType);
        foreach(var pair in data.Pawns)dict.Add(pair.Key,UpdateBar(pair.Value,old[pair.Key]));
        pawns.SetValue(saved,dict);
        enabled.SetValue(saved,data.Enabled);
        var set=(HashSet<string>)active.GetValue(saved);
        set.Clear();
        set.UnionWith(data.Enabled);
        single.SetValue(instance,normal);
        multi.SetValue(instance,group);
        forget.Invoke(null,null);
    }

    private static int Revision(string record)=>int.Parse(record.AsSpan(0,record.IndexOf(':')),System.Globalization.CultureInfo.InvariantCulture);
}
