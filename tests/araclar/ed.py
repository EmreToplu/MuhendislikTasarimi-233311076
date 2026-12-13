import sys
def apply(p, pairs):
    s=open(p,encoding='utf-8').read()
    for o,n in pairs:
        assert s.count(o)==1,(p,o[:70],s.count(o)); s=s.replace(o,n)
    open(p,'w',encoding='utf-8').write(s)
