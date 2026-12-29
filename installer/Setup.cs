using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml.Linq;
using System.Xml;
using Microsoft.Win32;

[assembly:AssemblyTitle("Library Search Paths Setup")]
[assembly:AssemblyVersion("1.2.0.0")]
[assembly:AssemblyFileVersion("1.2.0.0")]
namespace LibrarySearchPathsSetup {
 internal sealed class Target {
  public string RegistryPath,DisplayName,InstallRoot;
  public bool IsCircuitMaker;
  public override string ToString(){return DisplayName;}
 }
 internal static class Engine {
  internal const string Hrid="SchLibSearchPaths",Version="1.2.0.0";
  internal static readonly string DefaultDestination=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Altium","SchLibSearchPaths");
  internal static readonly string[] Files={"SchLibSearchPaths.dll","SchLibSearchPaths.ins","Control.ps1","README.md","LICENSE"};
  internal static readonly string[] CMFiles={"SchLibSearchPaths.dll","SchLibSearchPaths.ins"};
  internal static string CanonicalRoot(string root){return Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);}
  internal static string CMStateFolder(string root){return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Altium","SchLibSearchPaths-CircuitMaker",Hash(Encoding.UTF8.GetBytes(CanonicalRoot(root).ToUpperInvariant())));}
  internal static string Destination(Target target){return target.IsCircuitMaker?Path.Combine(target.InstallRoot,"System"):DefaultDestination;}
  internal static string Hash(byte[] data){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","");}
  internal static Dictionary<string,byte[]> Payload(bool circuitMaker=false){
   byte[] bytes;using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))using(var memory=new MemoryStream()){stream.CopyTo(memory);bytes=memory.ToArray();}
   if(Hash(bytes)!=PayloadManifest.Sha256)throw new InvalidDataException("The embedded installation package failed its integrity check.");
   var expected=new HashSet<string>(Files.Select(f=>"altium/"+f).Concat(CMFiles.Select(f=>"circuitmaker/"+f)),StringComparer.Ordinal);
   var seen=new HashSet<string>(StringComparer.Ordinal);
   string prefix=circuitMaker?"circuitmaker/":"altium/";
   var result=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
   using(var memory=new MemoryStream(bytes))using(var zip=new ZipArchive(memory,ZipArchiveMode.Read))foreach(var entry in zip.Entries){
    if(!expected.Contains(entry.FullName)||!seen.Add(entry.FullName))throw new InvalidDataException("Unexpected or duplicate installation package entry.");
    if(entry.FullName.StartsWith(prefix,StringComparison.Ordinal)||
       (circuitMaker&&(entry.FullName=="altium/LICENSE"||entry.FullName=="altium/README.md")))
     using(var input=entry.Open())using(var output=new MemoryStream()){input.CopyTo(output);result.Add(Path.GetFileName(entry.FullName),output.ToArray());}
   }
   if(seen.Count!=expected.Count||result.Count!=(circuitMaker?CMFiles.Length+2:Files.Length))throw new InvalidDataException("Incomplete installation package.");return result;
  }
  internal static List<Target> Discover(){
   var result=new List<Target>();
   foreach(var hive in new[]{RegistryHive.LocalMachine,RegistryHive.CurrentUser})foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32}){
    using(var root=RegistryKey.OpenBaseKey(hive,view))using(var uninstall=root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")){
     if(uninstall==null)continue;
     foreach(string name in uninstall.GetSubKeyNames())using(var key=uninstall.OpenSubKey(name)){
      string display=Convert.ToString(key.GetValue("DisplayName")),version=Convert.ToString(key.GetValue("DisplayVersion")),location=Convert.ToString(key.GetValue("InstallLocation"));
      if(display.StartsWith("CircuitMaker",StringComparison.OrdinalIgnoreCase)){
       TryAddCM(result,location);continue;
      }
      if(!display.StartsWith("Altium Designer",StringComparison.OrdinalIgnoreCase)||!name.Contains("{"))continue;
      System.Version parsed;if(!System.Version.TryParse(version,out parsed)||parsed.Major!=26)continue;
      string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"Altium",name,"Extensions","ExtensionsRegistry.xml");
      if(File.Exists(path)&&File.Exists(Path.Combine(location,"System","Altium.Edp.Interfaces.dll"))&&!result.Any(t=>String.Equals(t.RegistryPath,path,StringComparison.OrdinalIgnoreCase)))result.Add(new Target{RegistryPath=path,DisplayName=display+" ("+version+")"});
     }
    }
   }
   foreach(var folder in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}){
    string parent=Environment.GetFolderPath(folder);if(String.IsNullOrEmpty(parent))continue;
    foreach(string relative in new[]{@"Altium\CM2",@"Altium\CircuitMakerExtras",@"Altium\CircuitMaker-Extras",@"CircuitMakerExtras",@"CircuitMaker-Extras",@"Programs\CircuitMakerExtras",@"Programs\CircuitMaker-Extras"})TryAddCM(result,Path.Combine(parent,relative));
   }
   return result;
  }
  static void TryAddCM(List<Target> result,string path){
   if(String.IsNullOrWhiteSpace(path))return;
   try{var target=IdentifyCM(path);if(!result.Any(t=>t.IsCircuitMaker&&String.Equals(t.InstallRoot,target.InstallRoot,StringComparison.OrdinalIgnoreCase)))result.Add(target);}
   catch(ArgumentException){}catch(InvalidDataException){}catch(IOException){}catch(UnauthorizedAccessException){}
  }
  internal static Target IdentifyCM(string path){
   if(String.IsNullOrWhiteSpace(path)||path.Length<3||!Char.IsLetter(path[0])||path[1]!=Path.VolumeSeparatorChar||(path[2]!=Path.DirectorySeparatorChar&&path[2]!=Path.AltDirectorySeparatorChar))throw new InvalidDataException("Choose a local CircuitMaker installation folder.");
   string root=CanonicalRoot(path);
   if(root.Length<=3)throw new InvalidDataException("Choose the CircuitMaker application folder, not a drive root.");
   RequirePlainPath(root);
   string exe=Path.Combine(root,"CircuitMaker.exe"),system=Path.Combine(root,"System");
   RequirePlainPath(system);RequirePlainPath(exe);
   if(!File.Exists(exe)||!Directory.Exists(system)||!File.Exists(Path.Combine(system,"Altium.SDK.dll"))||!File.Exists(Path.Combine(system,"Altium.Edp.Interfaces.dll")))throw new InvalidDataException("Cannot find CircuitMaker.exe and its System SDK here.");
   // This PE has no reliable version resource. Limit this initial release to the
   // exact tested CircuitMaker/SDK build, including an unmodified Extras copy.
   var expected=new Dictionary<string,string>{
    {"CircuitMaker.exe","1FBAF3D5660DA839CFA130702CFFDBE740DFB5136B473318E09A099E55FA13EB"},
    {@"System\Altium.SDK.dll","92B33A64021556E6561A6293C4B96AA8E8359C11BC3A0BB73A5F2FEDE5C0041D"},
    {@"System\Altium.SDK.Interfaces.dll","E5E043D0E9C64F8CB2D1A763612A7D6B3FE4CBB4BCA14FD2DE485DEF60C45F05"},
    {@"System\Altium.Dxp.Interfaces.dll","A331F9D8E04B7A3630C7BEBE16111A0BB14E7E6A7BBFEEFD1A7A08817E72EFBC"},
    {@"System\Altium.Edp.Interfaces.dll","4046F37665D0262F62C20DE476B1BC871D7B9257F590AFC144B6EF47B31C6D29"},
    {@"System\Altium.Edp.Classes.dll","FED2AF7F8377AA73796BD91B304BF225561DA77094B4E29041731D67EE0EA6EF"},
    {@"System\Altium.ActiveBOM.Contracts.dll","84946F20594568C1BA4CAD692C4EF4C75D8E27BCCED81CCEEB039D76B9BC2F00"},
    {@"System\Altium.BOM.Contracts.dll","96D20F10180F54DD4ADA97C0A38CDD46C54EC5905836B015E94990AE2E2FB435"}
   };
   foreach(var item in expected){string file=Path.Combine(root,item.Key);RequirePlainPath(file);if(!File.Exists(file)||Hash(File.ReadAllBytes(file))!=item.Value)throw new InvalidDataException("Unsupported CircuitMaker executable or SDK build: "+item.Key);}

   using(var stream=File.OpenRead(exe))using(var reader=new BinaryReader(stream)){
    if(reader.ReadUInt16()!=0x5a4d)throw new InvalidDataException("Invalid CircuitMaker executable.");
    stream.Position=0x3c;stream.Position=reader.ReadUInt32();
    if(reader.ReadUInt32()!=0x4550||reader.ReadUInt16()!=0x14c)throw new InvalidDataException("CircuitMaker must use the supported 32-bit build.");
   }
   string name=root.IndexOf("extras",StringComparison.OrdinalIgnoreCase)>=0?"CircuitMaker Extras":"CircuitMaker";
   return new Target{IsCircuitMaker=true,InstallRoot=root,DisplayName=name+" 2.3 — "+root};
  }
  static void RequirePlainPath(string path){
   for(string here=Path.GetFullPath(path);!String.IsNullOrEmpty(here);here=Path.GetDirectoryName(here)){
    try{
     if((File.GetAttributes(here)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Linked or redirected paths are not supported: "+here);
    }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
   }
  }
  // CM command-line callers must supply a new local text report. Never reopen
  // the path to write a result and never write an error to a rejected path.
  internal static FileStream ReserveCMLog(string path,string targetRoot){
   if(String.IsNullOrWhiteSpace(path)||path.Length<4||!Char.IsLetter(path[0])||path[1]!=':'||(path[2]!='\\'&&path[2]!='/'))
    throw new InvalidDataException("Choose a new absolute local .txt or .log file.");
   foreach(string part in path.Substring(3).Split(new[]{'\\','/'})){
    if(String.IsNullOrWhiteSpace(part)||part.EndsWith(".")||part.EndsWith(" ")||part.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
     throw new InvalidDataException("Ambiguous or unsupported log path.");
    string stem=part.Split('.')[0].TrimEnd().ToUpperInvariant();
    if(new[]{"CON","PRN","AUX","NUL","CONIN$","CONOUT$","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9","LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9"}.Contains(stem))
     throw new InvalidDataException("Device names are not supported as log paths.");
   }
   string full=Path.GetFullPath(path);
   string ext=Path.GetExtension(full);
   if(!ext.Equals(".txt",StringComparison.OrdinalIgnoreCase)&&!ext.Equals(".log",StringComparison.OrdinalIgnoreCase))
    throw new InvalidDataException("Log destination must end in .txt or .log.");
   if(new DriveInfo(Path.GetPathRoot(full)).DriveType!=DriveType.Fixed)throw new InvalidDataException("Log destination must be on a fixed local drive.");
   string parent=Path.GetDirectoryName(full);
   if(!Directory.Exists(parent))throw new DirectoryNotFoundException("The log parent folder must already exist.");
   string target=CanonicalRoot(targetRoot);
   if(IsInside(full,target)||IsInside(full,CMStateFolder(target)))
    throw new InvalidDataException("Keep logs outside the selected application and add-on state folders.");
   RequirePlainPath(full);
   // CreateNew is atomic and fails for every existing file, link or directory.
   return new FileStream(full,FileMode.CreateNew,FileAccess.Write,FileShare.None);
  }
  static bool IsInside(string path,string root){
   return path.Equals(root,StringComparison.OrdinalIgnoreCase)||path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
  }
  internal static void RequireClosed(){if(Process.GetProcessesByName("X2").Length!=0||Process.GetProcessesByName("CircuitMaker").Length!=0)throw new InvalidOperationException("Save your work and close Altium and all CircuitMaker windows, then try again. The installer will not close them for you.");}
  internal static bool HasOwnedLibraries(string destination){
   string path=Path.Combine(destination,"state.json");if(!File.Exists(path))return false;
   var state=new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path)) as Dictionary<string,object>;
   if(state==null)throw new InvalidDataException("Could not read the extension ownership state.");
   object list;if(!state.TryGetValue("OwnedLibraries",out list))return false;
   var values=list as object[];if(values==null)throw new InvalidDataException("Invalid ownership list.");return values.Length>0;
  }
  internal static string Apply(Target target,string destination,bool remove){
   if(target.IsCircuitMaker)return ApplyCM(target,remove,CMStateFolder(target.InstallRoot));
   string full=Path.GetFullPath(destination);if(!Path.IsPathRooted(destination)||String.Equals(full,Path.GetPathRoot(full),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Invalid installation directory.");
   var payload=Payload();var doc=XDocument.Load(target.RegistryPath);if(doc.Root==null||doc.Root.Name!="Extensions")throw new InvalidDataException("Invalid Altium extension registry.");
   if(remove&&HasOwnedLibraries(full))throw new InvalidOperationException("First open Altium's Library Search Paths panel and clear its checkbox. This removes the automatic registrations. Then close Altium and run Remove again.");
   // Altium discovers extension files recursively: keep old INS/DLL files outside the live folder.
   string backup=Path.Combine(Path.GetDirectoryName(full),Path.GetFileName(full)+"-InstallBackups",DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));Directory.CreateDirectory(backup);
   string registryBackup=Path.Combine(backup,"ExtensionsRegistry.xml");File.Copy(target.RegistryPath,registryBackup);
   var existed=new HashSet<string>();foreach(string file in Files){string path=Path.Combine(full,file);if(File.Exists(path)){File.Copy(path,Path.Combine(backup,file));existed.Add(file);}}
   foreach(var item in doc.Root.Elements("Item").Where(e=>(string)e.Attribute("HRID")==Hrid).ToList())item.Remove();
   string temp=target.RegistryPath+".schlib-"+Guid.NewGuid().ToString("N")+".tmp";
   try {
    if(!remove){
     Directory.CreateDirectory(full);
     foreach(string file in Files)File.WriteAllBytes(Path.Combine(full,file),payload[file]);
     // The rejected experimental menu resource must never be loaded again.
     string oldMenu=Path.Combine(full,"SchLibSearchPaths.rcs");if(File.Exists(oldMenu))File.Move(oldMenu,Path.Combine(backup,"obsolete-menu.rcs.txt"));
     var item=new XElement("Item",new XAttribute("HRID",Hrid),new XAttribute("Guid","E3DE8765-9D4A-4E57-9CCF-82D6C9A1CEB4"));
     var fields=new Dictionary<string,string>{{"Path",full},{"Status","0"},{"VaultGuid",""},{"CreatedBy","Local extension"},{"CategoryGuid","793A1F67-0B22-4E01-A5DE-3176A1E8C60D"},{"CategoryName",""},{"ReadMe","README.md"},{"Help",""},{"Requirements","Altium Designer 26; tested on 26.11.1"},{"Title","Library Search Paths"},{"ShortDescription","Find SchLib files using existing project search paths."},{"LongDescription","Uses the original Project Options Search Paths. Includes an enable checkbox and enables the Search Paths tab."},{"SmallImage",""},{"LargeImage",""},{"Version",Version},{"VersionGuid","AE499EB6-3D56-419B-A92B-10D994D52935"},{"ReleasedDate",DateTime.Today.ToOADate().ToString(System.Globalization.CultureInfo.InvariantCulture)},{"ReleaseNotes","Single installer and in-Altium enable checkbox."},{"DateInstalled",DateTime.Today.ToOADate().ToString(System.Globalization.CultureInfo.InvariantCulture)}};
     foreach(var pair in fields)item.Add(new XElement(pair.Key,pair.Value));
     item.Add(new XElement("PlatformVersions",new XElement("DXP",new XAttribute("BuildNumber","1.0.16.43")),new XElement("EDP",new XAttribute("BuildNumber","1.0.16.43")),new XElement("MaxDXP",new XAttribute("BuildNumber","0.0.0.0")),new XElement("MaxEDP",new XAttribute("BuildNumber","0.0.0.0"))));doc.Root.Add(item);
    }
    var xmlSettings=new XmlWriterSettings {Indent=true,Encoding=new UTF8Encoding(false)};
    using(var writer=XmlWriter.Create(temp,xmlSettings))doc.Save(writer);
    File.Replace(temp,target.RegistryPath,null);
   }catch{
    if(File.Exists(temp))File.Delete(temp);
    if(!remove)foreach(string file in Files){string path=Path.Combine(full,file);if(existed.Contains(file))File.Copy(Path.Combine(backup,file),path,true);else if(File.Exists(path))File.Delete(path);}
    throw;
   }
   return (remove?"Extension removed. Files and settings were retained.":"Installed. Reopen Altium, then choose Panels > Library Search Paths.")+Environment.NewLine+"Backup: "+backup;
  }
  // CircuitMaker loads System extension INS/DLL pairs from its application directory.
  // The AD26 registry installer above is deliberately not used here.
  internal static string ApplyCM(Target target,bool remove,string stateFolder){
   target=IdentifyCM(target.InstallRoot);
   RequirePlainPath(stateFolder);Directory.CreateDirectory(stateFolder);
   string lockPath=Path.Combine(stateFolder,"installer.lock");RequirePlainPath(lockPath);
   using(var held=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
    return ApplyCMLocked(target,remove,stateFolder);
   }
  }
  static string ApplyCMLocked(Target target,bool remove,string stateFolder){
   string destination=Destination(target);
   var payload=Payload(true);
   string ownership=Path.Combine(stateFolder,"installed.json");
   string journal=Path.Combine(stateFolder,"transaction.pending");
   RequirePlainPath(ownership);RequirePlainPath(journal);
   if(File.Exists(journal))throw new InvalidOperationException("A previous CircuitMaker add-on transaction was interrupted. Inspect "+stateFolder+" and its backups before modifying this installation.");
   RequirePlainPath(Path.Combine(stateFolder,"state.json"));
   if(remove&&HasOwnedLibraries(stateFolder))throw new InvalidOperationException("First open this CircuitMaker installation's Library Search Paths panel and clear its checkbox. Then close CircuitMaker and retry Remove.");
   var old=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
   if(File.Exists(ownership)){
    var saved=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(ownership));
    if(saved==null||saved.Count!=CMFiles.Length||CMFiles.Any(f=>!saved.ContainsKey(f)))throw new InvalidDataException("Invalid add-on ownership marker.");
    old=saved;
   }
   foreach(string file in CMFiles){
    string path=Path.Combine(destination,file);RequirePlainPath(path);
    if(File.Exists(path)){
     if(!old.ContainsKey(file)||Hash(File.ReadAllBytes(path))!=old[file])throw new InvalidOperationException("Existing unowned or modified file: "+path+". Remove it using its original installer before proceeding.");
    } else if(old.ContainsKey(file))throw new InvalidOperationException("Previously installed add-on file is missing: "+path);
   }
   if(remove&&old.Count==0)return "This CircuitMaker installation does not have our installed add-on.";
   Directory.CreateDirectory(stateFolder);
   RequirePlainPath(Path.Combine(stateFolder,"installer-backups"));
   string backup=Path.Combine(stateFolder,"installer-backups",DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));
   Directory.CreateDirectory(backup);
   foreach(string file in CMFiles)if(old.ContainsKey(file))File.Copy(Path.Combine(destination,file),Path.Combine(backup,file));
   if(File.Exists(ownership))File.Copy(ownership,Path.Combine(backup,"installed.json"));
   var next=CMFiles.ToDictionary(f=>f,f=>Hash(payload[f]));
   byte[] marker=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(next));
   // Record the backups before sequential live changes. A controlled failure
   // rolls back completed replacements; an abrupt stop leaves the journal.
   using(var pending=new FileStream(journal,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
    byte[] data=Encoding.UTF8.GetBytes(backup);pending.Write(data,0,data.Length);pending.Flush(true);
   }
   var changed=new List<string>();
   try{
    if(!remove){
     foreach(string file in CMFiles)WriteAtomic(Path.Combine(destination,file),payload[file],()=>changed.Add(file),RequireClosed);
     // Names are in the extension-owned per-installation data directory, not System.
     WriteAtomic(Path.Combine(stateFolder,"README.md"),payload["README.md"]);
     WriteAtomic(Path.Combine(stateFolder,"LICENSE"),payload["LICENSE"]);
     WriteAtomic(ownership,marker);
    }else{
     foreach(string file in CMFiles){RequireClosed();File.Delete(Path.Combine(destination,file));changed.Add(file);}
     File.Delete(ownership);
    }
    File.Delete(journal);
   }catch{
    bool rollback=true;
    foreach(string file in changed)try{RequireClosed();string path=Path.Combine(destination,file);if(old.ContainsKey(file))WriteAtomic(path,File.ReadAllBytes(Path.Combine(backup,file)),null,RequireClosed);else if(File.Exists(path))File.Delete(path);}catch{rollback=false;}
    try{if(old.Count>0)WriteAtomic(ownership,File.ReadAllBytes(Path.Combine(backup,"installed.json")));else if(File.Exists(ownership))File.Delete(ownership);}catch{rollback=false;}
    if(rollback)File.Delete(journal);
    throw;
   }
   return (remove?"Removed this CircuitMaker add-on. Other installation files and settings were retained.":"Installed in the selected CircuitMaker folder only. Reopen it, choose Panels > Library Search Paths, and enable discovery if Search Paths is available.")+Environment.NewLine+"Backup: "+backup;
  }
  static void WriteAtomic(string path,byte[] data,Action after=null,Action before=null){
   RequirePlainPath(path);string tmp=path+".schlib-"+Guid.NewGuid().ToString("N")+".tmp";
   try{using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){stream.Write(data,0,data.Length);stream.Flush(true);}
    if(before!=null)before();
    if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
    if(after!=null)after();
   }finally{if(File.Exists(tmp))File.Delete(tmp);}
  }
  internal static void SelfTest(string folder){
   folder=Path.GetFullPath(folder);if(Directory.Exists(folder))throw new InvalidOperationException("The test folder must not already exist.");Directory.CreateDirectory(folder);
   string registry=Path.Combine(folder,"ExtensionsRegistry.xml"),destination=Path.Combine(folder,"fresh-profile","Altium","SchLibSearchPaths");
   File.WriteAllText(registry,"<Extensions><Item HRID=\"ExistingPlugin\"><Path>unchanged</Path></Item></Extensions>");
   var target=new Target{RegistryPath=registry,DisplayName="Test"};
   Apply(target,destination,false);
   foreach(string file in Files)if(!File.Exists(Path.Combine(destination,file)))throw new Exception("Fresh installation payload missing.");
   File.WriteAllText(Path.Combine(destination,"state.json"),"{\"Enabled\":false,\"OwnedLibraries\":[]}");
   string stateHash=Hash(File.ReadAllBytes(Path.Combine(destination,"state.json")));
   Apply(target,destination,false);Apply(target,destination,false);var doc=XDocument.Load(registry);
   byte[] registryBytes=File.ReadAllBytes(registry);if(registryBytes.Length>2&&registryBytes[0]==239&&registryBytes[1]==187&&registryBytes[2]==191)throw new Exception("Altium registry must use UTF-8 without a BOM.");
   if(Directory.GetFiles(destination,"*.ins",SearchOption.AllDirectories).Length!=1)throw new Exception("Backup registrations leaked into the live extension folder.");
   if(doc.Root.Elements("Item").Count(e=>(string)e.Attribute("HRID")==Hrid)!=1||doc.Root.Elements("Item").Count(e=>(string)e.Attribute("HRID")=="ExistingPlugin")!=1)throw new Exception("Registry preservation/idempotency failed.");
   var expected=Payload();foreach(string file in Files)if(Hash(File.ReadAllBytes(Path.Combine(destination,file)))!=Hash(expected[file]))throw new Exception("Payload copy failed.");
   if(Hash(File.ReadAllBytes(Path.Combine(destination,"state.json")))!=stateHash)throw new Exception("User settings changed.");
   File.WriteAllText(Path.Combine(destination,"state.json"),"{\"Enabled\":true,\"OwnedLibraries\":[\"C:\\\\example.SchLib\"]}");
   bool blocked=false;try{Apply(target,destination,true);}catch(InvalidOperationException){blocked=true;}if(!blocked)throw new Exception("Unsafe uninstall was not blocked.");
   File.WriteAllText(Path.Combine(destination,"state.json"),"{\"Enabled\":false,\"OwnedLibraries\":[]}");Apply(target,destination,true);doc=XDocument.Load(registry);
   if(doc.Root.Elements("Item").Any(e=>(string)e.Attribute("HRID")==Hrid)||doc.Root.Elements("Item").Count()!=1)throw new Exception("Uninstall preservation failed.");
   File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS: payload integrity, fresh installation with missing parent folders, install, idempotent upgrade, existing extension preservation, state preservation, owned-registration uninstall guard, clean unregister.");
  }
 }
 internal sealed class SetupForm:Form {
  readonly ComboBox target=new ComboBox();readonly TextBox status=new TextBox();readonly Button install=new Button(),remove=new Button();
  public SetupForm(){
   Text="Library Search Paths Setup 1.2.0 preview.1";ClientSize=new Size(580,350);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;Font=new Font("Segoe UI",9F);
   Controls.Add(new Label{Text="Library Search Paths",Font=new Font("Segoe UI",17F,FontStyle.Bold),AutoSize=true,Left=20,Top=18});
   Controls.Add(new Label{Text="Adds schematic libraries from existing project search paths.",AutoSize=true,Left=22,Top=58});
   Controls.Add(new Label{Text="Select Altium Designer or CircuitMaker installation",AutoSize=true,Left=22,Top=100});
   target.SetBounds(22,124,426,28);target.DropDownStyle=ComboBoxStyle.DropDownList;foreach(var item in Engine.Discover())target.Items.Add(item);Controls.Add(target);
   var browse=new Button{Text="Browse CM…",Left=455,Top=124,Width=103,Height=28};
   browse.Click+=(s,e)=>{using(var picker=new FolderBrowserDialog{Description="Choose the CircuitMaker or CircuitMaker Extras folder containing CircuitMaker.exe"})if(picker.ShowDialog()==DialogResult.OK){try{var chosen=Engine.IdentifyCM(picker.SelectedPath);target.Items.Add(chosen);target.SelectedItem=chosen;}catch(Exception ex){status.Text=ex.Message;}}};Controls.Add(browse);
   target.SelectedIndexChanged+=(s,e)=>{install.Enabled=remove.Enabled=target.SelectedItem!=null;status.Text="Selected: "+target.SelectedItem+"\r\nClose Altium and all CircuitMaker windows before proceeding.";};
   status.SetBounds(22,170,536,110);status.Multiline=true;status.ReadOnly=true;status.BorderStyle=BorderStyle.None;status.BackColor=SystemColors.Control;status.Text=target.Items.Count==0?"No supported installation was found. Use Browse CM to select a CircuitMaker 2.3 folder.":"Choose the exact installation. No selection is made automatically.";Controls.Add(status);
   install.Text="Install / Update";install.SetBounds(22,300,145,30);install.Enabled=false;install.Click+=(s,e)=>Run(false);Controls.Add(install);
   remove.Text="Remove";remove.SetBounds(180,300,100,30);remove.Enabled=false;remove.Click+=(s,e)=>Run(true);Controls.Add(remove);
   var close=new Button{Text="Close"};close.SetBounds(458,300,100,30);close.Click+=(s,e)=>Close();Controls.Add(close);CancelButton=close;
  }
  void Run(bool uninstall){try{Engine.RequireClosed();var chosen=(Target)target.SelectedItem;if(chosen==null)throw new InvalidOperationException("Choose an installation first.");status.Text=Engine.Apply(chosen,Engine.Destination(chosen),uninstall);}catch(UnauthorizedAccessException){status.Text="Windows denied write access. Close this installer, right-click it and choose Run as administrator.";}catch(Exception e){status.Text=e.Message;}}
 }
 internal static class Program {
  // CLI result codes: 0=successful operation and report, 1=refusal/error,
  // 2=operation succeeded but writing its reserved report failed. In case 2,
  // do not retry blindly; inspect the target in the interactive installer.
  static int RunCMCommand(string[] args){
   FileStream report;
   try{report=Engine.ReserveCMLog(args[2],args[1]);}
   catch(Exception e){TryConsoleError(e.Message);return 1;}
   bool completed=false;string message;
   try{
    Engine.RequireClosed();var chosen=Engine.IdentifyCM(args[1]);
    message=Engine.Apply(chosen,Engine.Destination(chosen),args[0]=="--remove-circuitmaker");
    completed=true;
   }catch(Exception e){message="ERROR: "+e;}
   bool logged=false;
   try{
    byte[] bytes=new UTF8Encoding(false).GetBytes(message+Environment.NewLine);
    report.Write(bytes,0,bytes.Length);report.Flush(true);logged=true;
   }catch(Exception e){TryConsoleError("Report write failed: "+e.Message);}
   finally{try{report.Dispose();}catch(Exception e){logged=false;TryConsoleError("Report close failed: "+e.Message);}}
   if(completed&&!logged){TryConsoleError("Operation succeeded; report unavailable. Do not retry blindly.");return 2;}
   return completed?0:1;
  }
  static void TryConsoleError(string message){try{Console.Error.WriteLine(message);}catch{}}
  [STAThread] static int Main(string[] args){
   // Handle all CM CLI outcomes separately. The legacy error handler below
   // must never open or overwrite a CM report path.
   if(args.Length>0&&(args[0]=="--install-circuitmaker"||args[0]=="--remove-circuitmaker")){
    if(args.Length!=3){TryConsoleError("Expected target installation and new report path.");return 1;}
    return RunCMCommand(args);
   }
   try {
    if(args.Length==2&&args[0]=="--self-test"){Engine.SelfTest(args[1]);return 0;}
    if(args.Length==3&&(args[0]=="--install"||args[0]=="--remove")){
     Engine.RequireClosed();var target=Engine.Discover().SingleOrDefault(t=>String.Equals(t.RegistryPath,args[1],StringComparison.OrdinalIgnoreCase));if(target==null)throw new InvalidOperationException("Unknown or unsupported Altium installation.");
     string message=Engine.Apply(target,Engine.DefaultDestination,args[0]=="--remove");File.WriteAllText(args[2],message);return 0;
    }
    Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new SetupForm());return 0;
   }catch(Exception e){
    if(args.Length>=2){string path=args.Length==3?args[2]:Path.Combine(Path.GetFullPath(args[1]),"error.txt");try{Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,e.ToString());}catch{}}
    else MessageBox.Show(e.Message,"Library Search Paths Setup",MessageBoxButtons.OK,MessageBoxIcon.Error);
    return 1;
   }
  }
 }
}
