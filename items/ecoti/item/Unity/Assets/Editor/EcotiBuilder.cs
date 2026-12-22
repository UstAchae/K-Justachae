using System;
using System.IO;
using System.Linq;
using EFT.Visual;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
// Builds the ECOTI's bundle from what item/prepare.py wrote to Assets/Source/blk: root (the clamp ring's frame) with
// LODGroup, Dress and PreviewPivot; the mesh node ecoti_pas29b_LOD0 and, under it, the empty ecoti_thermal_lens (the
// thermal objective, +z out of the lens) for the client's lens camera.
// Run: -executeMethod EcotiBuilder.Build
public static class EcotiBuilder {
 const string Src="Assets/Source/blk",Gen="Assets/Generated";
 static readonly string Out=Path.GetFullPath(Path.Combine(Application.dataPath,"../../built"));
 public const string BundleKey="ustachae_ecoti/ecoti_blk.bundle";
 [Serializable] public class Node {public string name,parent,mesh,mat;public float[] pos,rot;}
 [Serializable] public class Info {public string colour,item,root;public Node[] nodes;}

 static Vector3 V(float[] a)=>new Vector3(a[0],a[1],a[2]);
 static Quaternion Q(float[] a)=>new Quaternion(a[0],a[1],a[2],a[3]);
 static Vector3[] R3(BinaryReader r,int n){var a=new Vector3[n];for(int i=0;i<n;i++)a[i]=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());return a;}
 static Vector2[] R2(BinaryReader r,int n){var a=new Vector2[n];for(int i=0;i<n;i++)a[i]=new Vector2(r.ReadSingle(),r.ReadSingle());return a;}
 static Mesh ReadMesh(string path,string name){
  var mesh=new Mesh{name=name,indexFormat=IndexFormat.UInt32};
  using(var r=new BinaryReader(File.OpenRead(path))){
   int n=r.ReadInt32();r.ReadInt32();int s=r.ReadInt32();
   mesh.vertices=R3(r,n);mesh.normals=R3(r,n);mesh.uv=R2(r,n);mesh.subMeshCount=s;
   for(int i=0;i<s;i++){var a=new int[r.ReadInt32()];for(int j=0;j<a.Length;j++)a[j]=r.ReadInt32();mesh.SetTriangles(a,i,true);}
   if(r.BaseStream.Position!=r.BaseStream.Length)throw new Exception("Unread mesh bytes in "+path);
  }
  mesh.RecalculateTangents();mesh.RecalculateBounds();mesh.UploadMeshData(false);
  AssetDatabase.CreateAsset(mesh,Gen+"/mesh_"+name+".asset");return mesh;
 }
 static Texture2D Import(string path,TextureImporterType type,bool srgb){
  var im=(TextureImporter)AssetImporter.GetAtPath(path);
  im.textureType=type;im.sRGBTexture=srgb;im.mipmapEnabled=true;im.wrapMode=TextureWrapMode.Repeat;im.anisoLevel=4;im.maxTextureSize=2048;im.SaveAndReimport();
  return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
 }
 // Placeholder shader with the p0 shader's texture slots; finalize.py points the material at the game's shader.
 static Shader StubShader(){
  string p=Gen+"/EcotiStub.shader";
  File.WriteAllText(p,"Shader \"UstAchae/ECOTI/Stub\" { Properties { _MainTex (\"m\", 2D) = \"white\" {} _SpecMap (\"s\", 2D) = \"white\" {} _BumpMap (\"b\", 2D) = \"bump\" {} _Color (\"c\", Color) = (1,1,1,1) } SubShader { Pass { Color (1,1,1,1) } } }");
  AssetDatabase.ImportAsset(p,ImportAssetOptions.ForceSynchronousImport);return AssetDatabase.LoadAssetAtPath<Shader>(p);
 }

 public static void Build(){
  PlayerSettings.colorSpace=ColorSpace.Linear;
  if(AssetDatabase.IsValidFolder(Gen))AssetDatabase.DeleteAsset(Gen);
  Directory.CreateDirectory(Gen);Directory.CreateDirectory(Out);AssetDatabase.Refresh();
  var stub=StubShader();
  var info=JsonUtility.FromJson<Info>(File.ReadAllText(Src+"/info_ecoti.json"));
  var mat=new Material(stub){name=info.root+"_body"};
  mat.SetTexture("_MainTex",Import(Src+"/albedo_body.png",TextureImporterType.Default,true));
  mat.SetTexture("_SpecMap",Import(Src+"/spec_body.png",TextureImporterType.Default,false));
  mat.SetTexture("_BumpMap",Import(Src+"/normal_body.png",TextureImporterType.NormalMap,false));
  AssetDatabase.CreateAsset(mat,Gen+"/mat_body.asset");

  var root=new GameObject(info.root);
  var made=new System.Collections.Generic.Dictionary<string,Transform>();
  var renderers=new System.Collections.Generic.List<Renderer>();
  foreach(var n in info.nodes){
   var go=new GameObject(n.name);go.transform.SetParent(n.parent==""?root.transform:made[n.parent],false);
   go.transform.localPosition=V(n.pos);go.transform.localRotation=Q(n.rot);made[n.name]=go.transform;
   if(!string.IsNullOrEmpty(n.mesh)){
    var mesh=ReadMesh(Src+"/"+n.mesh+".bin",n.mesh);
    go.AddComponent<MeshFilter>().sharedMesh=mesh;
    var r=go.AddComponent<MeshRenderer>();r.sharedMaterial=mat;r.shadowCastingMode=ShadowCastingMode.On;r.receiveShadows=true;renderers.Add(r);
    var box=go.AddComponent<BoxCollider>();box.center=mesh.bounds.center;box.size=mesh.bounds.size;box.enabled=false;  // disabled like native items
   }
  }
  var all=renderers.ToArray();
  var lodGroup=root.AddComponent<LODGroup>();lodGroup.SetLODs(new[]{new LOD(0.02f,all)});lodGroup.size=0.15f;
  var dress=root.AddComponent<Dress>();dress.DecalTextureType=1;dress.Renderers=all;
  var b=all[0].bounds;foreach(var r in all)b.Encapsulate(r.bounds);
  var pivot=root.AddComponent<PreviewPivot>();
  pivot.pivotPosition=b.center;pivot.pivotRotation=new Quaternion(0f,1f,0f,-4.371139e-08f);pivot.scale=Vector3.one;
  // a 1x1 item lying on its side as the maker's photos show it: the lens to the left and a little toward the eye, the
  // ring up, seen a little from above (user: the first icon stood it on end), all of it centred (IconFraming)
  var view=Quaternion.AngleAxis(15f,Vector3.right)*Quaternion.AngleAxis(-120f,Vector3.up);
  pivot.Icon=IconFraming.Fit(root,new PreviewPivot.IconSettings{rotation=view,perspective=15,orthographicSize=10},1f);
  string prefab=Gen+"/"+info.root+".prefab";PrefabUtility.SaveAsPrefabAsset(root,prefab);UnityEngine.Object.DestroyImmediate(root);
  AssetDatabase.SaveAssets();
  var build=new AssetBundleBuild{assetBundleName=BundleKey,assetNames=new[]{prefab}};
  if(BuildPipeline.BuildAssetBundles(Out,new[]{build},BuildAssetBundleOptions.ChunkBasedCompression|BuildAssetBundleOptions.StrictMode,BuildTarget.StandaloneWindows64)==null)throw new Exception("Build failed");
  Debug.Log("ECOTI_BUILD_SUCCESS "+BundleKey);
 }
}
