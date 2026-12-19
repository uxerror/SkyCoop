using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;
const string original="A1D5753AE661D71A8B10306493F33321FB86277269A99A0935FF371BB9362D5F";
if(args.Length!=2)throw new Exception("Specify original SkyCoopServer.dll and NEW output file");
var bytes=File.ReadAllBytes(args[0]);
if(Convert.ToHexString(SHA256.HashData(bytes))!=original)throw new Exception("Not stock SkyCoop RebornV1 server");
using var asm=AssemblyDefinition.ReadAssembly(new MemoryStream(bytes));
var type=asm.MainModule.GetTypes().Single(t=>t.FullName=="SkyCoopServer.DataStr/SpawnRegionInstance");
var save=type.Methods.Single(m=>m.Name=="Save");
var il=save.Body.GetILProcessor();
var setter=save.Body.Instructions.Single(i=>i.Operand is MethodReference m && m.Name=="set_NextRespawnAllowed");
if(setter.Previous.Operand is not FieldReference fld || fld.Name!="m_NextRespawnAllowed" || fld.FieldType.MetadataType!=MetadataType.Single)throw new Exception("Unexpected IL");
// Only the DTO changes. For the strict '< CurrentTime' test MaxValue is unreachable.
// Compare to +infinity exactly, preserving normal and negative values. No runtime dependency.
il.InsertBefore(setter,il.Create(OpCodes.Dup));
il.InsertBefore(setter,il.Create(OpCodes.Ldc_R4,float.PositiveInfinity));
il.InsertBefore(setter,il.Create(OpCodes.Bne_Un_S,setter));
il.InsertBefore(setter,il.Create(OpCodes.Pop));
il.InsertBefore(setter,il.Create(OpCodes.Ldc_R4,float.MaxValue));
using var dest=File.Open(args[1],FileMode.CreateNew,FileAccess.Write);asm.Write(dest);
