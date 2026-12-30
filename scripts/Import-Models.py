"""Refresh shapes, block definitions and physical anchors from the model workshop."""
import copy, json, shutil, sys
from pathlib import Path
root = Path(__file__).resolve().parents[1]
src = Path(sys.argv[1]) if len(sys.argv)>1 else root.parent/'bbmodel/Better Bonfires/output'
assets = root/'assets/betterbonfires'
def read(p): return json.loads(p.read_text(encoding="utf-8-sig"))
def write(p,v):
    p.parent.mkdir(parents=True,exist_ok=True)
    p.write_text(json.dumps(v,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
plans=read(src/'assembly.json')
models=plans['models']+plans['ashVariants']
shapes=Path('shapes/block/bonfire')
textures={}
defs={}
turned={}
rows=[]
for m in models:
    cfg=m['cfg']
    key=cfg['id']
    path=shapes/(key+'.json')
    shape=read(src/'assets/betterbonfires'/path)
    for k,v in shape['textures'].items():
        assert v.startswith('game:') and textures.setdefault(k,v)==v
    (assets/shapes).mkdir(parents=True,exist_ok=True)
    shutil.copyfile(src/'assets/betterbonfires'/path,assets/path)
    lx=cfg['length']; lz=cfg['width']
    rx=int(lx>18); rz=int(lz>18)
    pot=cfg['mode'] in ['rack','mixed']
    rows.append(dict(id=key,fuel=cfg['fuel'],ash=cfg['ash'] if cfg['state']=='ash' else None,
                     length=lx,width=lz,layers=cfg['layers'],rack=len(m['sticks']),
                     stones=len(next(e['children'] for e in shape['elements'] if e['name']=='Windbreak')),
                     cells=[[c['x'],c['y'],c['z']] for c in m['cells']],
                     seats=[s['position'] for s in m['slots']],
                     kinds=[s['kind'] for s in m['slots']]))
    pattern='bonfire-'+key+'-*'
    halfx=min(lx/32,.5) if not rx else lx/32
    halfz=min(lz/32,.5) if not rz else lz/32
    height=(.84 if pot or key=='beacon' else .62 if key=='twigs' else .32)
    behavior=[{'name':'Unstable'},{'name':'HeatSource'}]
    if rx or rz:
        behavior.append({'name':'Multiblock','properties':{'sizex':1+2*rx,'sizey':1,'sizez':1+2*rz,
            'cposition':{'x':rx,'y':0,'z':rz},'offsetHitboxes':True}})
    defs[pattern]={
      'behaviors':behavior,
      'selectionbox':dict(x1=.5-halfx,y1=0,z1=.5-halfz,x2=.5+halfx,y2=height,z2=.5+halfz),
      'guiTransform':dict(origin=dict(x=.5,y=height*.4,z=.5),scale=round(21/max(lx,lz),3)),
      'tpHandTransform':dict(origin=dict(x=.5,y=.15,z=.5),scale=round(7/max(lx,lz),3)),
      'fpHandTransform':dict(origin=dict(x=.5,y=.15,z=.5),scale=round(7/max(lx,lz),3)),
      'groundTransform':dict(origin=dict(x=.5,y=0,z=.5),scale=round(7/max(lx,lz),3))
    }
    # Preserve all original codes. Only elongated beds need an additional
    # registered block for their rotated multiblock footprint.
    if rx != rz:
        rotated=copy.deepcopy(defs[pattern])
        props=rotated['behaviors'][-1]['properties']
        props.update(sizex=1,sizez=3,cposition=dict(x=0,y=0,z=1))
        for end in ('1','2'):
            box=rotated['selectionbox']
            box['x'+end],box['z'+end]=box['z'+end],box['x'+end]
        defs[f'bonfire-{key}ns-*']=rotated
        turned[key+'ns']=key
assert len(defs)==11+len(turned)
for material in ('charcoal','anthracite','lignite','coke','contaminated'):
    textures[material]='game:block/coal/'+material
textures['charcoaldust']='game:item/resource/crushed/charcoal'
textures['straw']='game:block/hay/normal-side'
textures['oakbark']='game:block/wood/bark/oak'
for stage in ('scorched','black','hot'):
    textures['straw'+stage]='betterbonfires:block/straw-'+stage
# Shift+H routes every design to the same illustrated guide.
block={
 'code':'bonfire','class':'BetterBonfire','entityClass':'BetterBonfire',
 'variantgroups':[{'code':'design','states':[r['id'] for r in rows]+list(turned)},{'code':'phase','states':['cold','lit','embers']}],
 'entityBehaviors':[{'name':'TemperatureSensitive'},{'name':'BetterRockHeater'}],
 'creativeinventoryByType':{f"bonfire-{r['id']}-cold":{'general':['*'],'decorative':['*'],'betterbonfires':['*']} for r in rows},
 'attributes':{'handbook':{'exclude':True}},
 'lightAbsorption':0,'blockmaterial':'Wood','drawtype':'json','renderpass':'OpaqueNoCull','faceCullMode':'NeverCull',
 'shapeByType':{**{f'bonfire-{k}-*':{'base':'betterbonfires:block/bonfire/'+v} for k,v in turned.items()},
                '*':{'base':'betterbonfires:block/bonfire/{design}'}},
 'textures':{k:{'base':v} for k,v in textures.items()},
 'lightHsvByType':{'*-lit':[7,7,16],'*-embers':[7,7,3],'*-cold':[0,0,0]},
 'sidesolid':{'all':False},'sideopaque':{'all':False},'collisionbox':None,
 'drops':[],'replaceable':10,'resistance':1.5,'maxstacksize':8,
 'sounds':{'place':'game:block/loosestone*','hit':'game:block/loosestone*','break':'game:block/loosestone*'}
}
for prop in next(iter(defs.values())):
    block[prop+'ByType']={k:d[prop] for k,d in defs.items()}
write(assets/'blocktypes/bonfire.json',block)
write(root/'src/BetterBonfires.Core/layouts.json',rows)
print(f'{len(rows)} models, {len(textures)} registered textures')
