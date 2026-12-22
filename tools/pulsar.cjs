// Regenerate the tracked Pulsar sources from the standalone plugin and native projects.
// Run with --check to verify a checkout, or --descriptor to write a local XML for HEAD.
const fs = require('node:fs')
const path = require('node:path')
const assert = require('node:assert/strict')
const { execFileSync } = require('node:child_process')
const work = path.resolve(__dirname, '..')
const [name,id,tooltip,content] = require('./pulsar.json')
const repo = 'haxwagon/SE2-'+name
const source = path.join(work,'Pulsar')
const check = process.argv.includes('--check') || process.argv.includes('--descriptor')
const generated = new Set()
const normalize = text=>text.replaceAll('\r\n','\n')
const put = (file,data)=>{
  const dest = path.join(source,file)
  generated.add(file)
  if(check){
    assert(fs.existsSync(dest) && normalize(fs.readFileSync(dest,'utf8'))===normalize(data), 'Regenerate Pulsar/'+file)
  } else {
    fs.mkdirSync(source,{recursive:true})
    fs.writeFileSync(dest,normalize(data))
  }
}
const esc = t=>t.replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;')
const read = file=>fs.readFileSync(path.join(work,file),'utf8')
const project = read('Plugin/'+name+'.csproj')
const dirs = ['Pulsar','Plugin/Game','Plugin/SE2Core']
const files = dir=>fs.readdirSync(path.join(work,dir)).filter(f=>f.endsWith('.cs'))
// Reuse original source directories, copying only the groups that need adaptations.
for(const file of files('Plugin')){
  let text=read('Plugin/'+file)
  if(file===name+'Plugin.cs'){
    const entry='public '+name+'Plugin(PluginHost host)'
    assert(text.includes(entry) && !/\bhost\b/.test(text.replace(entry,'')),name+' needs a PluginHost adapter')
    text=text.replace(entry,'public '+name+'Plugin()')
  }
  if(file==='InspectionModel.cs'){
    const method='typeof(InspectionModel).Assembly.GetManifestResourceStream'
    assert(text.includes(method))
    text=text.replace(method,'HaxAssets.Open')
  }
  put(file,text)
}
const assets=[]
const addAsset=(key,relative)=>{
  const data=relative.endsWith('.html') ? Buffer.from(normalize(read(relative))) : fs.readFileSync(path.join(work,relative))
  const b64=data.toString('base64')
  assert(data.equals(Buffer.from(b64,'base64')))
  assets.push('        "'+key+'" => new MemoryStream(Convert.FromBase64String("'+b64+'"), false),')
}
for(const dir of fs.readdirSync(path.join(work,'native')).sort()){
  if(dir.endsWith('.Checks'))continue
  if(dir!=='HaxInventory.Core'){dirs.push('native/'+dir);continue}
  // A source build has no MSBuild embedded-resource step.
  for(const file of files('native/'+dir)){
    let t=read('native/'+dir+'/'+file)
    // C# 14 may select the in-place Span overload on an array. These two
    // iterations need the non-mutating LINQ sequence in priority order.
    if(file==='Sorter.cs')t=t.replaceAll('bins.Reverse()', 'System.Linq.Enumerable.Reverse(bins)')
    if(file==='Rules.cs'){
      const method='typeof(Rules).Assembly.GetManifestResourceStream'
      assert(t.includes(method))
      t=t.replace(method,'HaxAssets.Open')
      addAsset('HaxInventory.preview.html','preview.html')
    }
    put(file,t)
  }
}
if(project.includes('models/inspection/')){
  const models=fs.readdirSync(path.join(work,'models/inspection')).filter(f=>f.endsWith('.hli')).sort()
  assert(models.length>0)
  for(const file of models)addAsset(name+'.'+file,'models/inspection/'+file)
}
const imports=['System','System.Collections.Generic','System.IO','System.Linq','System.Net.Http','System.Threading','System.Threading.Tasks']
put('Imports.cs',imports.map(n=>'global using '+n+';').join('\n')+'\n')
if(assets.length)put('HaxAssets.cs',[
  '// Generated from the project inspection models or stock report template.',
  'internal static class HaxAssets {',
  '    internal static Stream? Open(string name) => name switch {',
  ...assets,'        _ => null','    };','}',''
].join('\n'))
for(const dir of dirs){
  assert(!/Checks|tests|tools|obj|bin/i.test(dir))
  assert(files(dir).length>0,'Missing sources '+dir)
}

// Pulsar matches ZIP entry prefixes. Require a directory boundary to exclude sibling .Checks projects.
for (let i=0;i<dirs.length;i++) dirs[i]+='/'
for(const file of files('Pulsar'))assert(generated.has(file),'Remove stale Pulsar/'+file)
if(process.argv.includes('--descriptor')){
  const git = (...args)=>execFileSync('git',args,{cwd:work,encoding:'utf8'}).trim()
  assert.equal(path.resolve(git('rev-parse','--show-toplevel')),work,'Run this in a standalone clone')
  assert.equal(git('status','--porcelain','--',...dirs),'','Commit source changes before pinning a revision')
  const commit=git('rev-parse','HEAD')
  const xml=[
    '<?xml version="1.0" encoding="utf-8"?>',
    '<PluginData xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:type="GitHubPlugin">',
    '  <Id>'+id+'</Id>','  <RepoId>'+repo+'</RepoId>','  <FriendlyName>'+name+'</FriendlyName>',
    '  <Author>haxwagon</Author>','  <Tooltip>'+esc(tooltip)+'</Tooltip>',
    '  <Description>'+esc(tooltip+' '+content+' Single-player test build for Windows. Use a copy of your world.')+'</Description>',
    '  <SourceDirectories>',...dirs.map(d=>'    <Directory>'+esc(d)+'</Directory>'),'  </SourceDirectories>',
    '  <Hidden>false</Hidden>','  <Commit>'+commit+'</Commit>','</PluginData>',''
  ].join('\n')
  fs.writeFileSync(path.join(work,name+'.xml'),xml)
}
console.log(JSON.stringify({name,repo,id,dirs,assets:assets.length}))
