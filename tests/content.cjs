const fs=require("node:fs"),p=require("node:path"),assert=require("node:assert/strict")
const root=p.resolve(__dirname,"..")
const project="HaxOrbital",area="Orbital",expected=1
const read=file=>JSON.parse(fs.readFileSync(file,"utf8").replace(/^\uFEFF/,"")).$Value
const folder=p.join(root,"Mod",project), assets=p.join(folder,"Assets")
const vrg=read(p.join(folder,project+".vrgproj"))
assert.equal(vrg.Type,"Mod")
assert.equal(vrg.Name,project)
assert.deepEqual(vrg.ProjectDependencies.map(x=>x.Guid),["56dacb76-e25e-468a-9432-21964a9a0569"])
assert.equal(read(assets+".meta").InternalItems[0].DefinitionSetName,"World")
const ids=new Set([vrg.ProjectID.Guid])
const blocks=fs.readdirSync(assets,{withFileTypes:true}).filter(x=>x.isDirectory())
assert.equal(blocks.length,expected)
const labels=JSON.parse(fs.readFileSync(p.join(assets,project+".loc-texts"),"utf8"))
const group=read(p.join(assets,"SystemProjector","SystemProjector_Group.def"))
assert(labels[group.Name])
for(const {name} of blocks){
 const blockdir=p.join(assets,name)
 function load(part){
   const file=p.join(blockdir,name+"_"+part+(["Group","Kind"].includes(part)?".def":".partialdef"))
   const doc=read(file)
   const value=doc.Manipulator??doc
   assert.equal(value.Guid,read(file+".meta").AssetID)
   assert(!ids.has(value.Guid));ids.add(value.Guid)
   if(doc.Manipulator){
     assert.equal(doc.PartialDefinitionKind,"Copy")
     assert.notEqual(doc.BaseDefinition,value.Guid)
   }
   return value
 }
 const kind=load("Kind"),def=load("Block"),bind=load("Binding")
 const model=load("Model"),geometry=p.join(blockdir,"Geometry",name)
 const ref=file=>"{G}"+read(file+".meta").AssetID
 assert.equal(model.Model,ref(geometry+".model"))
 assert(model.BuildProgressModels.every(x=>x.Value.Model===model.Model))
 const source=read(geometry+".model")
 assert.equal(source.GeometryAssets[0].AssetReference,ref(geometry+".fbx"))
 assert(fs.statSync(geometry+".fbx").size>1024)
 assert.equal(source.CollisionShapesAsset.AssetReference,ref(geometry+"_collision.gltf"))
 const collision=JSON.parse(fs.readFileSync(geometry+"_collision.gltf","utf8"))
 assert.equal(collision.extensions.MSFT_collision_primitives.colliders.length,1)
 assert.equal(collision.buffers[0].uri,name+"_collision.bin")
 assert.equal(collision.buffers[0].byteLength,fs.statSync(geometry+"_collision.bin").size)
 assert.equal(def.BlockKind,kind.Guid)
 assert.equal(def.UIData.Name,kind.Name)
 assert(labels[def.UIData.Name] && labels[kind.Description])
 const icon=p.join(blockdir,name+"_Icon.png")
 assert.equal(def.UIData.Icon,"{G}"+read(icon+".meta").AssetID)
 assert.equal(fs.readFileSync(icon).readUInt32BE(16),200)
 assert.equal(kind.BlockGroups[0].Value,group.Guid)
 assert.equal(group.Subcategories[0].Value,"dd74ab72-433e-4952-8188-d3d83c3d5ade")
 for(const side of ["Server","Client"]){
   const prefab=load(side),comp=load(side+"Composition")
   const changes=comp.Components.Changed
   assert.equal(prefab._entity.Definition,comp.Guid)
   assert(changes.some(change=>change.Value.Definition===def.Guid && comp.Components.Keys[change.Index]))
   assert(changes.some(change=>change.Value.Definition===model.Guid && comp.Components.Keys[change.Index]))
   if(side==="Server")assert.equal(bind.ServerComposite,comp.Guid)
   else assert.equal(bind.ClientPrefab,prefab.Guid)
 }
 for(const file of [p.join(root,"models/blocks",area,name+".blend"),p.join(root,"models/inspection",name+".hli")])assert(fs.statSync(file).size>1024)
 console.log("PASS",name,"menu, block, binding, models")
}

