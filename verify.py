"""Static checks, no game access. Run from repository root with Python 3."""
import json,re,xml.etree.ElementTree as ET
from pathlib import Path
from zipfile import ZipFile
from hashlib import sha256
def read(p):
    return Path(p).read_text(encoding="utf-8-sig")
def config(p):
    obj=json.loads(read(p))
    assert obj["schemaVersion"]==1
    return obj
version=ET.parse("Directory.Build.props").findtext(".//Version")
assert version=="1.1.1"
for project in Path(".").glob("*/*.csproj"):
    ET.parse(project)
source="\n".join(read(p) for p in Path(".").glob("TowerDefence*/*.cs"))
for suffix,name in [("",""),(".fika","Fika")]:
    assert f'BepInPlugin("andrew.towerdefence{suffix}", "023037-TowerDefence{name}", "{version}")' in source
assert all(v not in source for v in ("TrySelectInitialWave","KeyCode.F5","BotSpawnTest"))
assert "clearedWaves != index" in source and "clearedWaves == WaveTotal" in source
zone=config("Assets/Zones/Customs_Hangar.json")
assert zone["zoneId"]=="hangar" and zone["mapId"]=="bigmap" and zone["boundary"]["closed"]
points=zone["boundary"]["points"]
def inside(p):
    x,y=p["x"],p["z"]
    return sum((a["z"]>y)!=(b["z"]>y) and x<a["x"]+(b["x"]-a["x"])*(y-a["z"])/(b["z"]-a["z"]) for a,b in zip(points,points[1:]+points[:1]))%2
assert len(points)==8 and inside(zone["playerSpawn"])
assert len(zone["enemySpawns"])==4 and not any(map(inside,zone["enemySpawns"]))
plans=config("Assets/Config/Difficulties.json")["difficulties"]
assert [p["id"] for p in plans]==["child","easy","normal","hard","very_hard","impossible"]
roles=set(re.findall(r'"(\w+)"',read("TowerDefence/DifficultyManager.cs").split("SupportedRoles =")[1].split("};")[0]))
for p,counts in zip(plans,[[4,8,12,16,20],[4,8,16,24,28],[8,16,20,8,12],[4,8,4,8,4],[12,7,14,9,17],[22]]):
    assert [sum(g["count"] for g in w["groups"]) for w in p["waves"]]==counts
    assert p["autoStartSeconds"]==(300 if p["id"] in ("hard","very_hard") else None)
    for w in p["waves"]:
        assert sum(g.get("maxCount",g["count"]) for g in w["groups"])<=64
        for g in w["groups"]:
            assert g["role"] in roles and g["side"]=="Savage" and 1<=g["count"]<=g.get("maxCount",g["count"])
assets=["Assets/Config/Difficulties.json","Assets/Zones/Customs_Hangar.json","Assets/Maps/HangarPlan.jpg"]
ET.parse("Package.targets")
prefix="BepInEx/plugins/TowerDefence/"
data={"INSTALL.txt":Path("INSTALL.txt"),"LICENSE":Path("LICENSE")}
data.update({prefix+f:Path(f) for f in assets})
assert all(p.stat().st_size>0 for p in data.values())
print("Static checks passed: metadata, projects, zone, six presets, resources.")
for suffix in ("","-Solo"):
    archive=Path("dist")/f"023037-TowerDefence-{version}{suffix}.zip"
    if not archive.exists():
        print(f"{archive.name} absent. Package verification skipped.")
        continue
    dlls=[prefix+"TowerDefence.dll"]
    if not suffix:
        dlls.append("Optional-Fika/"+prefix+"TowerDefence.Fika.dll")
    with ZipFile(archive) as z:
        names=[n for n in z.namelist() if not n.endswith("/")]
        assert sorted(names)==sorted(list(data)+dlls),names
        for name,path in data.items():
            assert z.read(name)==path.read_bytes(),name
        hashes=read(archive.with_suffix(".sha256")).lower()
        assert sha256(archive.read_bytes()).hexdigest() in hashes
        for name in dlls:
            dll=z.read(name)
            assert dll.startswith(b"MZ") and sha256(dll).hexdigest() in hashes,name
        print(f"{archive.name} contents and hashes match.")
