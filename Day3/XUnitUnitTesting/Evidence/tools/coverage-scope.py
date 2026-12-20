import sys, re, xml.etree.ElementTree as ET
from collections import defaultdict
root = ET.parse(sys.argv[1]).getroot()
scope = ["QuotesApi.Auth.RefreshTokenService","QuotesApi.Auth.TokenService","QuotesApi.Auth.JwtOptions",
         "QuotesApi.Models.Quote","QuotesApi.Models.RefreshToken","QuotesApi.Models.Result","QuotesApi.Models.DomainError",
         "QuotesApi.Infrastructure.SystemClock","QuotesApi.Infrastructure.CollectionNameFormatter","QuotesApi.Models.User"]
agg = defaultdict(lambda: {"lines":{}, "files":set()})
for c in root.iter("class"):
    name = c.get("name"); base = re.split(r"[/<`]", name)[0]
    key = next((s for s in scope if base == s or base.startswith(s+"`")), None)
    if not key: continue
    agg[key]["files"].add(c.get("filename"))
    for l in c.iter("line"):
        n=(c.get("filename"),int(l.get("number")))
        hits=int(l.get("hits")); cc=l.get("condition-coverage")
        cov=tot=0
        if cc:
            m=re.search(r"\((\d+)/(\d+)\)",cc); cov,tot=int(m[1]),int(m[2])
        prev=agg[key]["lines"].get(n,(0,0,0))
        agg[key]["lines"][n]=(max(prev[0],hits), max(prev[1],cov), max(prev[2],tot))
print(f"{'Class':52} {'Lines':>12} {'Line%':>7} {'Branches':>10} {'Branch%':>8}")
T=[0,0,0,0]; unc=[]
for k in scope:
    if k not in agg: print(k,"(no coverable code)"); continue
    L=agg[k]["lines"]; lc=sum(1 for v in L.values() if v[0]>0); lt=len(L)
    bc=sum(v[1] for v in L.values()); bt=sum(v[2] for v in L.values())
    T[0]+=lc;T[1]+=lt;T[2]+=bc;T[3]+=bt
    print(f"{k:52} {lc:>5}/{lt:<6} {100*lc/lt:6.1f}% {bc:>4}/{bt:<5} {(100*bc/bt if bt else 100):6.1f}%")
    for (f,n),v in sorted(L.items()):
        if v[0]==0 or v[1]<v[2]: unc.append((k,f,n,v))
print(f"{'TOTAL (unit-test scope)':52} {T[0]:>5}/{T[1]:<6} {100*T[0]/T[1]:6.1f}% {T[2]:>4}/{T[3]:<5} {100*T[2]/T[3]:6.1f}%")
print("\nUncovered lines / partially covered branches in scope:")
for k,f,n,v in unc: print(f"  {k}  {f}:{n}  hits={v[0]} branches={v[1]}/{v[2]}")
