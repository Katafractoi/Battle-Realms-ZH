using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using System.Threading;

public class PatchFile {
 public string path, sourceSha256, targetSha256, patch, patchSha256;
 public long sourceBytes, targetBytes;
}
public class PatchManifest { public string version, steamBuild; public PatchFile[] files; }
public class BackupManifest { public string version, gameRoot, state, steamBuild, installerRevision, operation; public PatchFile[] files; public int completed; public Dictionary<string,string> before; }
public class SourceProfile { public string id, version, steamBuild; public PatchFile[] files; }
public class CompatibilityManifest { public string version, steamBuild; public SourceProfile[] profiles; }
public static class BRZHInstaller {
 static JavaScriptSerializer json;
 static string package=AppDomain.CurrentDomain.BaseDirectory;
 static StreamWriter log;
 static string logPath="";
 static void Trace(string text) { if(log!=null) {log.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+text);log.Flush();} }
 static void Say(string text) { Trace(text);Console.WriteLine(text); }
 static void OpenLog() {
  Exception last=null;
  foreach(string parent in new [] {Path.Combine(package,"logs"),Path.Combine(Path.GetTempPath(),"BRZH-logs")}) {
   try { Directory.CreateDirectory(parent);string p=Path.Combine(parent,"BRZH-v0.96-r1-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".log");log=new StreamWriter(new FileStream(p,FileMode.CreateNew,FileAccess.Write,FileShare.Read),new UTF8Encoding(true));log.AutoFlush=true;logPath=p;return; }
   catch(Exception e) {last=e;}
  }
  throw new IOException("无法创建安装日志，尚未操作游戏。请把完整安装包解压到可写的普通文件夹后重试。",last);
 }
 static string NormalizeRoot(string input) {
  string value=(input??"").Trim();
  if(value.Length>=2&&((value[0]=='"'&&value[value.Length-1]=='"')||(value[0]=='“'&&value[value.Length-1]=='”')))value=value.Substring(1,value.Length-2).Trim();
  if(String.IsNullOrEmpty(value)||!Path.IsPathRooted(value))throw new Exception("请填写完整的游戏根目录路径。可在 Steam 中右键 Battle Realms → 管理 → 浏览本地文件取得；不要选 Data 或 Interface 子目录。");
  return Path.GetFullPath(value).TrimEnd('\\','/');
 }
 static string Input(string label) { Say(label);string value=Console.ReadLine();if(value==null)throw new EndOfStreamException("输入已关闭，操作停止。");return value; }
 static void WaitForExit(string message) {
  Console.WriteLine(message);
  while(Console.KeyAvailable)Console.ReadKey(true);
  while(Console.ReadKey(true).Key!=ConsoleKey.Escape) { }
 }
 static string Sha(string p) { using(var f=File.OpenRead(p)) using(var h=SHA256.Create()) return BitConverter.ToString(h.ComputeHash(f)).Replace("-",""); }
 static string Child(string root,string rel) {
  NoLink(root);
  if(String.IsNullOrEmpty(rel)||Path.IsPathRooted(rel))throw new Exception("清单路径无效。");
  string p=Path.GetFullPath(Path.Combine(root,rel)), prefix=Path.GetFullPath(root).TrimEnd('\\','/')+Path.DirectorySeparatorChar;
  if(!p.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new Exception("清单路径超出目录。");
  string dir=Path.GetDirectoryName(p);
  while(dir.Length>=prefix.Length) {
   if(Directory.Exists(dir)&&(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new Exception("目标路径含目录链接，已停止。");
   dir=Path.GetDirectoryName(dir);
  }
  if(File.Exists(p)&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new Exception("目标文件是链接，已停止。");
  return p;
 }
 static void Guard(string root) {
  string prefix=Path.GetFullPath(root).TrimEnd('\\','/')+Path.DirectorySeparatorChar;
  foreach(var p in Process.GetProcesses()) using(p) {
   if(p.Id==Process.GetCurrentProcess().Id)continue;
   try { string name=p.MainModule.FileName; if(name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("游戏目录中有程序正在运行，请先正常退出游戏。不会强行关闭任何进程。"); }
   catch(InvalidOperationException e) { if(e.Message.StartsWith("游戏目录"))throw; }
   catch(System.ComponentModel.Win32Exception) { }
  }
 }
 static void BuildGuard(string root,string build) {
  if(!Directory.Exists(root))throw new Exception("游戏根目录不存在。");
  var common=Directory.GetParent(root);var apps=common==null?null:common.Parent;
  string path=apps==null?"":Path.Combine(apps.FullName,"appmanifest_1025600.acf");
  if(!File.Exists(path))throw new Exception("未找到 Steam AppID 1025600 清单。请从 Steam 管理菜单浏览本地文件并选择游戏根目录。");
  string text=File.ReadAllText(path);var actual=Regex.Match(text,"\"buildid\"\\s+\"([^\"]+)\"");
  if(!Regex.IsMatch(text,"\"appid\"\\s+\"1025600\"")||!actual.Success||actual.Groups[1].Value!=build)throw new Exception("版本不兼容：仅验证 Steam Build ID "+build+"；检测到 "+(actual.Success?actual.Groups[1].Value:"未知")+"。未覆盖资源，请使用匹配版本的安装包。");
  var state=Regex.Match(text,"\"StateFlags\"\\s+\"(\\d+)\"");
  if(!state.Success||state.Groups[1].Value!="4")throw new Exception("Steam 尚未完成安装、验证或更新。请等待下载完成后再试。");
 }
 static void CopyExactly(Stream input,Stream output,long bytes) {
  if(bytes<0)throw new Exception("补丁长度无效。"); byte[] buf=new byte[1024*1024];
  while(bytes>0) { int n=input.Read(buf,0,(int)Math.Min(bytes,buf.Length)); if(n==0)throw new EndOfStreamException("补丁或原文件不完整。");output.Write(buf,0,n);bytes-=n; }
 }
 static void Apply(string source,string patch,string target,PatchFile f) {
  using(var src=File.OpenRead(source)) using(var inp=File.OpenRead(patch)) using(var gz=new GZipStream(inp,CompressionMode.Decompress)) using(var rd=new BinaryReader(gz)) using(var dst=new FileStream(target,FileMode.CreateNew,FileAccess.Write)) {
   if(Encoding.ASCII.GetString(rd.ReadBytes(8))!="BRZHDP1\0")throw new Exception("补丁格式无效。");
   while(true) { int tag=rd.ReadByte();if(tag==255)break;long count;
    if(tag==0) { long off=rd.ReadInt64();count=rd.ReadInt64();if(off<0||count<0||off>src.Length-count)throw new Exception("补丁复制范围无效。");if(dst.Position>f.targetBytes-count)throw new Exception("补丁超出目标范围。");src.Position=off;CopyExactly(src,dst,count); }
    else if(tag==1) { count=rd.ReadInt64();if(count<0||dst.Position>f.targetBytes-count)throw new Exception("补丁数据范围无效。");CopyExactly(gz,dst,count); }
    else throw new Exception("补丁操作无效。");
   }
   if(gz.ReadByte()!=-1||dst.Length!=f.targetBytes)throw new Exception("补丁目标长度无效。");
  }
  if(Sha(target)!=f.targetSha256)throw new Exception("生成资源校验失败，原文件未更改。");
 }
 static PatchManifest Manifest() {
  if(Sha(Child(package,"patch-manifest.json"))!=ManifestDigest)throw new Exception("资源清单校验失败，请完整解压正确的汉化0.96测试版安装包。");
  var m=json.Deserialize<PatchManifest>(File.ReadAllText(Path.Combine(package,"patch-manifest.json"),Encoding.UTF8));
  if(m.version!="v0.96"||m.steamBuild!="27655118"||m.files==null||m.files.Length!=37)throw new Exception("安装清单不符合此版本。");
  if(m.files.Select(f=>f.path.ToLowerInvariant()).Distinct().Count()!=m.files.Length)throw new Exception("清单含重复文件。");
  foreach(var f in m.files) {
   Child(package,f.patch);
   string p=f.path.Replace('/','\\');
   if(!(p.StartsWith("AIProfiles\\")&&p.EndsWith(".ini")||p=="Interface\\Interface.H2O"||p=="Interface\\Interface_Text.H2O"||p=="Levels\\Levels_Multi.H2O"||p.StartsWith("Sound\\Dialogue\\")&&p.EndsWith(".H2O")))throw new Exception("清单含非汉化资源。");
  }
  return m;
 }
 // Trusted profiles are package-authenticated, never learned from backup.json.
 const string InstallerRevision="r1";
 const string ManifestDigest="E80EB74687F9BE8DC2B3D7676DE7426D1977C568C80502A44FD51D987222982A";
 const string CompatibilityDigest="EE0583A2D42E5897C17A870A2C0A7F25BA4089E89B14B45C8ACDCC12D3ABDD5B";
 static void NoLink(string path) {
  if((File.Exists(path)||Directory.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new Exception("路径含链接，已停止："+path);
 }
 static Mutex TakeLock(string root) {
  string id;using(var h=SHA256.Create())id=BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(root.ToUpperInvariant()))).Replace("-","");
  // Keep the same per-root lock as the v0.95 r2 installer.
  var m=new Mutex(false,"Local\\BRZH-r2-"+id);bool owned=false;
  try {try{owned=m.WaitOne(0);}catch(AbandonedMutexException){owned=true;}if(!owned)throw new Exception("此游戏目录已有安装或还原操作，请先等待该操作结束。");return m;}
  catch {m.Dispose();throw;}
 }
 static bool Same(string a,string b) {return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
 static SourceProfile[] Profiles(PatchManifest m) {
  string path=Child(package,"compatibility.json");
  if(!File.Exists(path)||Sha(path)!=CompatibilityDigest)throw new Exception("兼容清单缺失或校验失败，请完整解压本安装包。");
  var c=json.Deserialize<CompatibilityManifest>(File.ReadAllText(path,Encoding.UTF8));
  if(c.version!=m.version||c.steamBuild!=m.steamBuild||c.profiles==null||c.profiles.Length!=2)throw new Exception("兼容清单版本不匹配。");
  var paths=new HashSet<string>(m.files.Select(f=>f.path),StringComparer.OrdinalIgnoreCase);
  foreach(var p in c.profiles) {
   if(p.version!="v0.95"||p.steamBuild!="25733254"||p.files.Length!=37||!paths.SetEquals(p.files.Select(f=>f.path)))throw new Exception("兼容清单的路径或版本不匹配。");
  }
  var current=new SourceProfile {id="v0.96-r1",version=m.version,steamBuild=m.steamBuild,files=m.files};
  return new [] {current}.Concat(c.profiles).ToArray();
 }
 static Dictionary<string,string> Snapshot(string root,PatchManifest m,SourceProfile[] profiles) {
  BuildGuard(root,m.steamBuild);Guard(root);NoLink(root);var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  foreach(var f in m.files) {
   string p=Child(root,f.path);if(!File.Exists(p))throw new Exception("资源缺失，未覆盖任何文件："+f.path+"。请使用 Steam 验证游戏文件完整性。");
   string h=Sha(p);
   if(!Same(h,f.sourceSha256)&&!profiles.Any(v=>v.files.Any(x=>Same(x.path,f.path)&&Same(x.targetSha256,h))))throw new Exception("未知修改或其他 MOD，已停止："+f.path+"\n实际 SHA256："+h+"\n保留现有文件。需要原版时可通过 Steam 验证游戏文件完整性。");
   result[f.path]=h;
  }
  return result;
 }
 static bool MatchProfile(BackupManifest j,SourceProfile profile) {
  if(j.version!=profile.version)return false;
  // Only the certified r1 backup predates the steamBuild journal field.
  if(j.steamBuild!=profile.steamBuild&&!(profile.id=="v0.95-legacy-r1"&&String.IsNullOrEmpty(j.steamBuild)))return false;
  if(j.files==null||j.files.Length!=profile.files.Length||j.files.Any(f=>f==null||String.IsNullOrEmpty(f.path)))return false;
  var files=j.files.ToDictionary(f=>f.path,StringComparer.OrdinalIgnoreCase);
  foreach(var f in profile.files) {
   PatchFile saved;
   if(!files.TryGetValue(f.path,out saved)||!Same(f.sourceSha256,saved.sourceSha256)||f.sourceBytes!=saved.sourceBytes||
      !Same(f.targetSha256,saved.targetSha256)||f.targetBytes!=saved.targetBytes)return false;
  }
  return true;
 }
 static string FindBackup(string root,PatchManifest m,SourceProfile[] profiles,Dictionary<string,string> before) {
  string parent=Path.Combine(root,"BRZH-backups");NoLink(parent);
  if(File.Exists(parent))throw new Exception("BRZH-backups 被文件占用，未修改资源。");
  if(!Directory.Exists(parent))return null;
  foreach(string dir in Directory.GetDirectories(parent,"v0.9?-*").OrderByDescending(s=>s)) {
   try {
    NoLink(dir);string path=Child(dir,"backup.json");if(!File.Exists(path))throw new Exception("缺少 backup.json");
    var j=json.Deserialize<BackupManifest>(File.ReadAllText(path,Encoding.UTF8));
    if(j==null||String.IsNullOrEmpty(j.gameRoot)||!Same(Path.GetFullPath(j.gameRoot).TrimEnd('\\','/'),root)||j.completed<0||j.completed>37)throw new Exception("备份目录或记录不匹配");
    var profile=profiles.FirstOrDefault(p=>MatchProfile(j,p));
    if(profile==null)throw new Exception("备份的原版和目标不属于同一认证发行版本");
    // A complete older backup may supply only byte-identical originals. Steam's
    // new Interface files must come from the live game or a current backup.
    foreach(var old in profile.files) {
     var f=m.files.First(x=>Same(x.path,old.path));
     if(!Same(before[f.path],f.sourceSha256)&&!Same(old.sourceSha256,f.sourceSha256))throw new Exception("缺少本版原版资源："+f.path);
     string p=Child(dir,old.path);
     if(!File.Exists(p)||new FileInfo(p).Length!=old.sourceBytes||!Same(Sha(p),old.sourceSha256))throw new Exception("原版备份不完整或损坏："+old.path);
    }
    Say("已验证完整备份（"+profile.id+"）："+dir);return dir;
   } catch(Exception e) {Trace("跳过不可用备份："+dir+"；原因："+e.Message);}
  }
  return null;
 }
 static void CheckPatches(PatchManifest m) {
  foreach(var f in m.files) {string p=Child(package,f.patch);if(!File.Exists(p)||!Same(Sha(p),f.patchSha256))throw new Exception("安装包差分损坏，未修改资源："+f.patch);}
 }
 static void CheckSources(string root,PatchManifest m) {
  var profiles=Profiles(m);var before=Snapshot(root,m,profiles);
  if(before.Any(p=>!Same(p.Value,m.files.First(f=>Same(f.path,p.Key)).sourceSha256))&&FindBackup(root,m,profiles,before)==null)throw new Exception("已识别认证汉化，但未找到完整可信的原版备份。请保留现有文件，并使用 Steam 验证修复官方文件。");
  CheckPatches(m);
  Say("Steam Build ID 27655118、37项资源与全部安装差分校验通过；未修改游戏。");
 }
 static void WritableAndReserved(string root,PatchManifest m) {
  foreach(var f in m.files) {
   string p=Child(root,f.path);if((File.GetAttributes(p)&FileAttributes.ReadOnly)!=0)throw new Exception("资源为只读，未改变权限或覆盖文件："+f.path);
   foreach(string suffix in new [] {".brzh-restore",".brzh-rollback",".brzh-r2-next",".brzh-r2-undo"}) {
    string q=Child(root,f.path+suffix);if(File.Exists(q)||Directory.Exists(q))throw new Exception("存在先前暂存文件，已在替换前停止："+q+"。请保留该文件与备份后联系维护者。");
   }
  }
 }
 static void CopyChecked(string source,string target,string expected) {
  Directory.CreateDirectory(Path.GetDirectoryName(target));File.Copy(source,target,false);
  if(!Same(Sha(target),expected))throw new Exception("副本校验失败，尚未开始资源替换："+target);
 }
 static void WriteJournal(string backup,BackupManifest j) {
  string path=Child(backup,"backup.json"),next=Child(backup,"backup.json.new");
  using(var f=new FileStream(next,FileMode.CreateNew,FileAccess.Write,FileShare.None))using(var w=new StreamWriter(f,new UTF8Encoding(false)))w.Write(json.Serialize(j));
  if(File.Exists(path))File.Replace(next,path,null);else File.Move(next,path);
 }
 static void AssertSnapshot(string root,PatchManifest m,Dictionary<string,string> expected) {
  Guard(root);foreach(var f in m.files)if(!Same(Sha(Child(root,f.path)),expected[f.path]))throw new Exception("操作期间资源发生变化，已停止："+f.path);
 }
 // In 1.62 even an unmodified English game exits when Options > MODs opens
 // without a Mods directory. Never change its contents or remove it on restore.
 static void EnsureMods(string root) {
  string dir=Path.Combine(root,"Mods");
  if(Directory.Exists(dir))return;
  Directory.CreateDirectory(dir);
  Say("已创建空 Mods 目录，以便打开 1.62 模组管理器。");
 }
 static void Install(string root) {Change(root,true);}
 static void Restore(string root) {Change(root,false);}
 static void Change(string root,bool install) {
  var m=Manifest();var profiles=Profiles(m);var before=Snapshot(root,m,profiles);
  bool original=m.files.All(f=>Same(before[f.path],f.sourceSha256));
  if(!install&&original) {Say("当前37项已经是已验证原版，未改动文件或旧备份。");return;}
  string saved=original?null:FindBackup(root,m,profiles,before);
  if(!original&&saved==null)throw new Exception("无法凑齐本版的37项可信原版资源，未覆盖文件。请保留旧备份。可在 Steam 库中右键游戏 → 属性 → 已安装文件 → 验证游戏文件的完整性。");
  if(install) {
   CheckPatches(m);
   if(File.Exists(Path.Combine(root,"Mods")))throw new IOException("游戏目录中已有名为 Mods 的文件，无法创建模组目录。未覆盖资源。");
   if(m.files.All(f=>Same(before[f.path],f.targetSha256))) {EnsureMods(root);Say("本版37项资源已安装且有可信原版备份，未重复覆盖。");return;}
  }
  WritableAndReserved(root,m);
  string parent=Path.Combine(root,"BRZH-backups");NoLink(parent);if(File.Exists(parent))throw new Exception("备份目录被文件占用。");
  string work=Path.Combine(parent,"v0.96-r1-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N"));
  if(Directory.Exists(work)||File.Exists(work))throw new Exception("事务目录已存在，未覆盖任何文件。");
  foreach(var f in m.files)foreach(string prefix in new [] {"","before/","stage/","undo/"}) {string p=Child(work,prefix+f.path);if(File.Exists(p)||Directory.Exists(p))throw new Exception("暂存路径冲突，未覆盖资源。");}
  long needed=m.files.Sum(f=>f.sourceBytes+(install?f.targetBytes:f.sourceBytes)+2*new FileInfo(Child(root,f.path)).Length)+67108864;
  if(new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace<needed)throw new Exception("没有足够空间保存完整原版、操作前副本和回退暂存，未修改资源。");
  Guard(root);Directory.CreateDirectory(work);
  var j=new BackupManifest {version=m.version,steamBuild=m.steamBuild,installerRevision=InstallerRevision,operation=install?"install":"restore",gameRoot=root,state="preparing",files=m.files,completed=0,before=before};WriteJournal(work,j);
  Say("本次完整备份及恢复记录："+work);
  foreach(var f in m.files) {
   string originalRoot=Same(before[f.path],f.sourceSha256)?root:saved;
   CopyChecked(Child(originalRoot,f.path),Child(work,f.path),f.sourceSha256);
   CopyChecked(Child(root,f.path),Child(work,"before/"+f.path),before[f.path]);
   CopyChecked(Child(work,"before/"+f.path),Child(work,"undo/"+f.path),before[f.path]);
   string next=Child(work,"stage/"+f.path);Directory.CreateDirectory(Path.GetDirectoryName(next));
   if(install)Apply(Child(work,f.path),Child(package,f.patch),next,f);else CopyChecked(Child(work,f.path),next,f.sourceSha256);
  }
  foreach(var f in m.files) {
   string wanted=install?f.targetSha256:f.sourceSha256;
   if(!Same(Sha(Child(work,f.path)),f.sourceSha256)||!Same(Sha(Child(work,"stage/"+f.path)),wanted)||!Same(Sha(Child(work,"undo/"+f.path)),before[f.path]))throw new Exception("全部暂存校验未通过，原游戏资源未替换。");
  }
  BuildGuard(root,m.steamBuild);AssertSnapshot(root,m,before);WritableAndReserved(root,m);
  j.state=install?"installing":"restoring";WriteJournal(work,j);var changed=new List<PatchFile>();
  try {
   foreach(var f in m.files) {
    Guard(root);string wanted=install?f.targetSha256:f.sourceSha256,current=Child(root,f.path),next=Child(work,"stage/"+f.path);
    if(!Same(Sha(current),before[f.path])||!Same(Sha(next),wanted))throw new Exception("替换前即时校验失败："+f.path);
    if(!Same(before[f.path],wanted)) {File.Replace(next,current,null);changed.Add(f);if(!Same(Sha(current),wanted))throw new Exception("资源替换后校验失败："+f.path);}
    j.completed++;WriteJournal(work,j);
   }
   foreach(var f in m.files)if(!Same(Sha(Child(root,f.path)),install?f.targetSha256:f.sourceSha256))throw new Exception("最终37项校验失败。");
   if(install)EnsureMods(root);
   j.state=install?"installed":"restored";WriteJournal(work,j);
   Say(install?"安装完成，37项资源校验通过。":"还原完成，37项已验证原版资源校验通过。");Say("旧备份和旧日志均保留。本次记录："+work);
  } catch(Exception failure) {
   string recovery;
   try {
    BuildGuard(root,m.steamBuild);Guard(root);
    foreach(var f in changed) {
     string actual=Sha(Child(root,f.path)),wanted=install?f.targetSha256:f.sourceSha256;
     if((!Same(actual,wanted)&&!Same(actual,before[f.path]))||!Same(Sha(Child(work,"undo/"+f.path)),before[f.path]))throw new Exception("回退前发现未知变化，未继续覆盖："+f.path);
    }
    foreach(var f in changed.AsEnumerable().Reverse()) {
     Guard(root);string target=Child(root,f.path);if(Same(Sha(target),before[f.path]))continue;
     File.Replace(Child(work,"undo/"+f.path),target,null);if(!Same(Sha(target),before[f.path]))throw new Exception("回退校验失败："+f.path);
    }
    AssertSnapshot(root,m,before);j.state="rolled_back_after_error";recovery="已校验回退到本次操作前的37项状态。";
   } catch(Exception rollback) {j.state="recovery_required";recovery="自动回退停止："+rollback.Message+"。请保留全部备份；正常关闭游戏后可重试还原，未知修改须先通过 Steam 验证修复。";}
   WriteJournal(work,j);throw new Exception("本次操作未完成。"+recovery+"\n恢复记录："+work,failure);
  }
 }

 static string FindRoot() {
  var steam=Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");string path=steam==null?null:steam.GetValue("SteamPath")as string;
  if(path==null)return "";var libraries=new List<string>{path};string vdf=Path.Combine(path,"steamapps","libraryfolders.vdf");
  if(File.Exists(vdf))foreach(Match match in Regex.Matches(File.ReadAllText(vdf),"\"path\"\\s+\"([^\"]+)\""))libraries.Add(match.Groups[1].Value.Replace("\\\\","\\"));
  return libraries.Select(p=>Path.Combine(p,"steamapps","common","Battle Realms")).FirstOrDefault(Directory.Exists)??"";
 }
 public static int Main(string[] args) {
  bool interactive=args.Length==0;int result=1;Mutex held=null;string completion="操作失败，按 Esc 退出";
  try {
   OpenLog();Console.OutputEncoding=Encoding.UTF8;Console.InputEncoding=Encoding.UTF8;
   json=new JavaScriptSerializer { MaxJsonLength=8000000 };
   Trace("BRZH v0.96 installer r1；交互="+interactive+"；安装包="+package+"；工作目录="+Environment.CurrentDirectory);
   string action,root;
   if(interactive) {
    Say("汉化0.96测试版\nSteam AppID 1025600 | 已验证 Build ID 27655118 | 安装器修订号 r1\n非官方测试版。先备份存档、正常退出游戏；请使用英文文本语言（ENG）。\n日志："+logPath);
    root="";try{root=FindRoot();}catch(Exception e){Trace("自动检测目录失败，可手动输入："+e);}
    string choice=null;
    string input=Input("请先粘贴游戏根目录完整路径（可带双引号）。直接回车采用检测结果：\n"+(String.IsNullOrEmpty(root)?"未检测到，请手动填写。":root));
    // Accept the previous menu-first workflow too.
    if(input.Trim()=="1"||input.Trim()=="2") {choice=input.Trim();input=Input("请输入游戏根目录；直接回车采用检测结果：\n"+root);}
    else if(input.Trim()=="3") {Say("已取消，未操作游戏。");completion="已取消，按 Esc 退出";result=0;return result;}
    if(!String.IsNullOrWhiteSpace(input))root=input;
    root=NormalizeRoot(root);Say("已选择游戏根目录："+root);
    if(choice==null) {
     while(true) {choice=Input("1 安装汉化\n2 还原已验证原版资源\n3 退出\n请输入 1、2 或 3：").Trim();if(choice=="1"||choice=="2"||choice=="3")break;Say("输入无效，请重新输入 1、2 或 3。尚未操作游戏。");}
    }
    if(choice=="3") {Say("已取消，未操作游戏。");completion="已取消，按 Esc 退出";result=0;return result;}
    action=choice=="1"?"--install":"--restore";
   }
   else { if(args.Length!=2)throw new Exception("用法：--check / --install / --restore 加游戏目录。");action=args[0];root=args[1]; }
   root=NormalizeRoot(root);held=TakeLock(root);Trace("操作="+action+"；游戏根目录="+root);
   if(action=="--check") {CheckSources(root,Manifest());}
   else if(action=="--install")Install(root);else if(action=="--restore")Restore(root);else throw new Exception("未知操作。");
   completion=action=="--install"?"安装完成，按 Esc 退出":action=="--restore"?"还原完成，按 Esc 退出":"检查完成，按 Esc 退出";
   result=0;Say("操作成功。日志："+logPath);return result;
  } catch(Exception e) {
   try {Trace("操作失败，退出码 1。完整异常："+e);Console.Error.WriteLine("操作失败（退出码 1）："+e.Message+"\n日志："+(String.IsNullOrEmpty(logPath)?"未能创建日志。":logPath));}catch{}
   return 1;
  }
  finally {
   if(held!=null) {try{held.ReleaseMutex();held.Dispose();}catch{}}
   if(interactive) {try{WaitForExit(completion);}catch{}}
   if(log!=null) {try{Trace("程序退出，代码="+result);log.Dispose();}catch{}}
  }
 }
}
