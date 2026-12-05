#!/usr/bin/env python3
"""Skyrim SE/AE .ess reader for Aldric's playthrough. Run with: python3 -I skyrim_save_parser.py SAVE.ess
Pure Python (no lz4 module needed). Treat save files as untrusted: keep them in their own directory.
Decodes: header, misc stats, player perks, added spells, favourites, skills (actor values 6-23),
inventory of the player and of any actor tied to the follower quest, player-made potions/poisons,
attributes (current/maximum/base), base skills, active effects and Survival Mode needs.
Items show as hex form IDs (no name tables)."""
import sys, struct, zlib, json, datetime

def nm(i): return '%08X'%i
# Extra-data sizes from UESP Skyrim_Mod:Save_File_Format/Extra_data (fixed-size types only)
XSZ={0x16:0,0x17:0,0x1C:3,0x1D:0,0x1E:4,0x1F:1,0x21:3,0x22:3,0x23:3,0x24:2,0x25:4,0x27:4,0x28:4,0x2C:1,
 0x2E:5,0x2F:4,0x32:3,0x38:3,0x3D:0,0x3E:7,0x45:3,0x48:3,0x49:1,0x4D:1,0x4F:2,0x53:4,0x54:1,0x55:4,0x58:7,
 0x59:4,0x5D:4,0x65:3,0x68:3,0x6A:7,0x70:3,0x85:3,0x8E:3,0x92:3,0x95:7,0x96:1,0x9B:5,0x9C:1,0x9D:3,0x9F:6,
 0xA0:4,0xA4:3,0xB0:8}
def vs(d,p):
    b=d[p]; k=b&3
    if k==0: return b>>2,p+1
    if k==1: return (b|(d[p+1]<<8))>>2,p+2
    return (b|(d[p+1]<<8)|(d[p+2]<<16))>>2,p+3
def inv_list(d,p,rid):
    n,p=vs(d,p); out=[]
    for _ in range(n):
        i=rid(d[p:p+3]); c=struct.unpack_from('<i',d,p+3)[0]; p+=7; nl,p=vs(d,p); ex=[]
        if nl>8: raise ValueError
        for _ in range(nl):
            ne,p=vs(d,p)
            if ne>16: raise ValueError
            for _ in range(ne):
                t=d[p]; p+=1; ex.append(t)
                if t in (0x88,0x8C):
                    k,p=vs(d,p); p+=(7 if t==0x88 else 3)*k
                elif t==0x99:
                    q=p+10
                    if struct.unpack_from('<i',d,p+6)[0]==-2 and d[p:p+6]==bytes(6): q+=2+struct.unpack_from('<H',d,q)[0]
                    p=q
                elif t==0x21: ex.append(('own',rid(d[p:p+3]))); p+=3
                elif t in XSZ: p+=XSZ[t]
                else: raise ValueError
        out.append((i,c,ex))
    return out,p
def inventory(d,rid):
    """Inventory offset in an ACHR change form varies with its flags; take the longest list that parses cleanly."""
    best=None
    for p in range(min(len(d)-4,4000)):
        try: out,_=inv_list(d,p,rid)
        except (ValueError,IndexError,struct.error): continue
        if len(out)>=3 and all(i for i,_,_ in out) and (best is None or len(out)>len(best)): best=out
    if not best: return None
    # ExtraOwnership (0x21) on a stack in the player's inventory: owner refID kept as 'owner' (stolen items keep their owner).
    res=[]
    for i,c,ex in best:
        r=dict(item=nm(i),id='%08X'%i,count=c)
        if 0x16 in ex or 0x17 in ex: r['worn']=True
        own=[o for t,o in (e for e in ex if isinstance(e,tuple))]
        if own: r['owner']='%08X'%own[0]; r['owner_name']=nm(own[0])
        res.append(r)
    return res

PERKS = {0x000F2CA6:'Novice Alteration',0x000F2CA7:'Novice Conjuration',0x000F2CA8:'Novice Destruction',
 0x000F2CAA:'Novice Restoration',0x000C44B7:'Apprentice Alteration',0x000C44BF:'Apprentice Destruction',
 0x000C44C0:'Adept Destruction',0x000581E7:'Augmented Flames 1',0x0010FCF8:'Augmented Flames 2',
 0x000581EA:'Augmented Frost 1',0x0010FCF9:'Augmented Frost 2',0x00058200:'Augmented Shock 1',
 0x000153CF:'Destruction Dual Casting',0x000640B3:'Mystic Binding',0x000153D2:'Impact',0x0010D969:'Well Rested (hidden)',0x00053128:'Magic Resistance 1',
 0x000D7999:'Mage Armor 1',0x000D799A:'Mage Armor 2',0x000D799B:'Mage Armor 3',0x000BEE97:'Enchanter 1',
 0x000C367C:'Enchanter 2',0x000C367D:'Enchanter 3',0x000581F4:'Recovery 1',0x000581F5:'Recovery 2',
 0x000E5F49:'Mage Stone (stone perk)',0x0006BC37:'MGEnthirVendorPerk (hidden)'}
SPELLS = {0x00012FCD:'Flames',0x00012FCC:'Healing',0x00012FD0:'Firebolt',0x0001C789:'Fireball',
 0x0002B96B:'Frostbite',0x0002B96C:'Ice Spike',0x0002DD2A:'Sparks',0x0002DD29:'Lightning Bolt',
 0x0005DB90:'Fire Rune',0x000204C3:'Conjure Flame Atronach',0x000640B6:'Conjure Familiar',
 0x000211EB:'Bound Sword',0x0007E8E1:'Raise Zombie',0x0005AD5C:'Oakflesh',0x0005AD5D:'Stoneflesh',
 0x00043324:'Candlelight',0x000211EE:'Detect Life',0x0004DEE8:'Courage',0x00021143:'Clairvoyance',
 0x00013018:'Lesser Ward',0x000AA022:'Dragonskin',0x000E5F47:'Mage Stone (ability)'}
SKILLS = ['One-Handed','Two-Handed','Archery','Block','Smithing','Heavy Armor','Light Armor','Pickpocket',
 'Lockpicking','Sneak','Alchemy','Speech','Alteration','Conjuration','Destruction','Illusion','Restoration','Enchanting']

# ---- Additions 25 Nov 2026 (explorer). Layouts marked "inferred" were worked out from this playthrough's saves
# (matching counts against the in-game stats), not taken from published format documentation.
KEEP={0,8,9,13,16,31,34,38,48}   # QUST, NPC_, BOOK, INGR, FACT, WOOP, LCTN, ENCH change forms (type codes per UESP Save_File_Format/Change_Forms)
MONTHS=['Morning Star','Sun\'s Dawn','First Seed','Rain\'s Hand','Second Seed','Midyear','Sun\'s Height',
 'Last Seed','Hearthfire','Frostfall','Sun\'s Dusk','Evening Star']
CRIME={0x000267E3:'Eastmarch',0x000267EA:'Whiterun',0x0002816B:'The Rift',0x0002816C:'The Reach',0x0002816D:'Hjaalmarch',
 0x0002816E:'The Pale',0x0002816F:'Winterhold',0x00028170:'Falkreath',0x00029DB0:'Haafingar',0x00028848:'Imperial',
 0x00028849:'Stormcloak',0x00028713:'Orcs',0x0010B1FC:'Cidhna Mine'}
# Word wall locations per shout, from UESP Skyrim:Word_Wall (fetched 25 Nov 2026)
WORDWALLS={"Ancient's Ascent":'Animal Allegiance','Angarvunde':'Animal Allegiance',"Ysgramor's Tomb":'Animal Allegiance',
 'Northwind Summit':'Aura Whisper','Valthume':'Aura Whisper','Volunruud':'Aura Whisper',"Vahlok's Tomb":'Battle Fury',
 'Ironbind Barrow':'Become Ethereal','Lost Valley Redoubt':'Become Ethereal','Ustengrav':'Become Ethereal',
 "Saering's Watch":'Bend Will','Benkongerike':'Cyclone','Kolbjorn Barrow':'Cyclone','White Ridge Sanctum':'Cyclone',
 'Eldersblood Peak':'Disarm','Silverdrift Lair':'Disarm','Snow Veil Sanctum':'Disarm','Dead Crone Rock':'Dismay',
 'Lost Tongue Overlook':'Dismay',"Shalidor's Maze":'Dismay','Raven Rock Mine':'Dragon Aspect','Temple of Miraak':'Dragon Aspect',
 'Arcwind Point':'Drain Vitality','Dimhollow Crypt':'Drain Vitality','Forgotten Vale':'Drain Vitality',
 'Dragontooth Crater':'Elemental Fury','Shriekwind Bastion':'Elemental Fury',"Dustman's Cairn":'Fire Breath',
 'Sunderstone Gorge':'Fire Breath','Throat of the World':'Fire Breath','Bonestrewn Crest':'Frost Breath',
 'Folgunthur':'Frost Breath','Skyborn Altar':'Frost Breath','Frostmere Crypt':'Ice Form','Mount Anthor':'Ice Form',
 'Saarthal':'Ice Form','Ragnvald':"Kyne's Peace","Rannveig's Fast":"Kyne's Peace",'Shroud Hearth Barrow':"Kyne's Peace",
 'Autumnwatch Tower':'Marked for Death','Forsaken Cave':'Marked for Death',"Hag's End":'Slow Time','Korvanjund':'Slow Time',
 'Labyrinthian':'Slow Time','Forelhost':'Storm Call','High Gate Ruins':'Storm Call','Skuldafn':'Storm Call',
 'Shearpoint':'Throw Voice','Bleak Falls Barrow':'Unrelenting Force',"Dead Men's Respite":'Whirlwind Sprint',
 'Volskygge':'Whirlwind Sprint'}
# Faction names: 0DB1 and 1F259 recalled (PlayerFaction, College of Winterhold), not checked against a source.
FACTIONS={0x00000DB1:'PlayerFaction (recalled)',0x0001F259:'College of Winterhold (recalled)'}
def png(rgba,w,h):
    import zlib as z
    raw=b''.join(b'\0'+rgba[y*w*4:(y+1)*w*4] for y in range(h))
    def ch(t,d): return struct.pack('>I',len(d))+t+d+struct.pack('>I',z.crc32(t+d)&0xffffffff)
    return b'\x89PNG\r\n\x1a\n'+ch(b'IHDR',struct.pack('>IIBBBBB',w,h,8,6,0,0,0))+ch(b'IDAT',z.compress(raw,9))+ch(b'IEND',b'')
def load_ingr(): return {}
def extras(out,cfs,gd,rid,shot):
    import base64
    rgba,w,h=shot
    if w and h and len(rgba)==w*h*4:
        rgba=bytes(b for i in range(0,len(rgba),4) for b in (rgba[i],rgba[i+1],rgba[i+2],255))
        out['header']['screenshot_png_b64']=base64.b64encode(png(rgba,w,h)).decode()
    # in-game date: vanilla globals GameYear 35, GameMonth 36, GameDay 37, GameHour 38, GameDaysPassed 39
    g=gd.get(3,b''); gl={}
    if g:
        n,p=vs(g,0)
        for _ in range(n): gl[rid(g[p:p+3])]=struct.unpack_from('<f',g,p+3)[0]; p+=7
    # player location (global data 1): nextObjectId u32, worldspace refID, cell x i32, cell y i32, cell/worldspace refID, x,y,z.
    # Outdoors the second ref equals the worldspace and x,y are world units (cell = x/4096); indoors it is the interior cell.
    l=gd.get(1,b'')
    if len(l)>=30:
        ws=rid(l[4:7]); cx,cy=struct.unpack_from('<ii',l,7); c2=rid(l[15:18]); x,y,z=struct.unpack_from('<fff',l,18)
        out['position']={'worldspace':'%08X'%ws,'worldspace_name':nm(ws),'cell':'%08X'%c2,'outdoors':c2==ws,
                         'cell_xy':[cx,cy],'xyz':[round(x),round(y),round(z)]}
    if 0x35 in gl:
        hr=gl.get(0x38,0); mo=int(gl.get(0x36,0))
        out['game_time']={'year':'4E %d'%gl[0x35],'month':MONTHS[mo] if 0<=mo<12 else mo,'day':int(gl.get(0x37,0)),
            'time':'%02d:%02d'%(int(hr),int(round((hr%1)*60))%60),'days_passed':round(gl.get(0x39,0),2)}
    by=lambda t:[c for c in cfs if c[2]==t]
    # crime factions (FACT, change flag 0x80000000). Inferred layout: reactions (flag 0x4: vsval n, n x [refID,i32,i32]),
    # faction flags u32 (flag 0x2), then 16 bytes whose first two u32 vary per hold. Meaning of the two counters not confirmed.
    crime=[]
    for i,cfl,_,d in by(31):
        if i not in CRIME: continue
        p=0
        try:
            if cfl&4: n,p=vs(d,0); p+=11*n
            if cfl&2: p+=4
            a,b_=struct.unpack_from('<II',d,p) if cfl&0x80000000 else (0,0)
        except (IndexError,struct.error): continue
        if cfl&0x80000000: crime.append({'hold':CRIME[i],'faction':'%08X'%i,'counter_a':a,'counter_b':b_})
    out['crime_inferred']=crime
    # ingredients: INGR change flag 0x80000000, u32 bitmask of known effects (bit 0 = first effect). Inferred.
    ING=load_ingr(); ing=[]
    for i,cfl,_,d in by(16):
        if cfl&0x80000000 and len(d)>=4:
            m=struct.unpack_from('<I',d,0)[0]; effs=ING.get(i)
            ing.append({'id':'%08X'%i,'name':nm(i),'mask':m,'effects':[{'name':(effs[k] if effs else 'effect %d'%(k+1)),'known':bool(m>>k&1)} for k in range(4)]})
    out['ingredients_known']=sorted(ing,key=lambda x:x['name'])
    # books: BOOK change flag 0x40 = read, 0x20 = skill granted (counts match the Books Read / Skill Books Read stats)
    out['books_read']=sorted([{'id':'%08X'%i,'name':nm(i),'skill_book':bool(cfl&0x20)} for i,cfl,_,d in by(13) if cfl&0x40],key=lambda x:x['name'])
    # cleared locations: LCTN change flag 0x80000000 (count matches the Dungeons Cleared stat). Inferred.
    cl=sorted(nm(i) for i,cfl,_,d in by(38) if cfl&0x80000000)
    out['locations_cleared']=cl
    out['word_walls_inferred']=[{'location':l,'shout':WORDWALLS[l]} for l in cl if l in WORDWALLS]
    # words of power: WOOP change forms (only words whose state changed are stored). Byte 2 nonzero on one word, matching
    # "Words Of Power Unlocked 1": read as unlocked. Word names are not in the ID tables yet.
    out['words_of_power']=[{'id':'%08X'%i,'name':nm(i),'unlocked_inferred':len(d)>2 and d[2]!=0} for i,cfl,_,d in by(34)]
    # quests: QUST change data starts u16 runtime flags, vsval stage count, then (u16 stage, u8 flags; bit 0 = done).
    # Flag bits (CommonLibSSE naming, recalled, not checked): 0x1 enabled, 0x2 completed, 0x20 displayed in HUD, 0x40 failed.
    # 0x2 on Unbound/Before the Storm/Dragon Rising/Bleak Falls Barrow etc. fits the Quests Completed stats.
    qs=[]
    for i,cfl,_,d in by(8):
        if not cfl&2 or len(d)<3: continue
        qf=struct.unpack_from('<H',d,0)[0]; st=[]
        try:
            n,p=vs(d,2)
            for _ in range(n):
                st.append((struct.unpack_from('<H',d,p)[0],d[p+2])); p+=3
        except (IndexError,struct.error): pass
        done=sorted(s for s,f in st if f&1)
        state='completed' if qf&2 else 'failed' if qf&0x40 else 'running' if qf&1 else 'stopped'
        qs.append({'id':'%08X'%i,'name':nm(i),'flags':'%04X'%qf,'state':state,'stages_done':done,
                   'stage_max':max(done) if done else None,'stages_known':len(st)})
    out['quests']=sorted(qs,key=lambda q:q['name'])
    # enchantments: every ENCH change form in Saves 4-6 is one Aldric could have learned (Fortify Magicka, Resist Magic,
    # Silent Moons Enchant, ...); read as "learned by disenchanting". Inferred.
    out['enchantments_known_inferred']=sorted({nm(i) for i,cfl,_,d in by(48)})
    # player factions: NPC_ change form of the player base (00000007). With change flag 0x2 the data starts with the
    # 24-byte ACBS block, followed (flag 0x40) by vsval n, n x (refID, i8 rank). Inferred from Save 6; rank -1 = left.
    fac=[]
    for i,cfl,_,d in by(9):
        if i==7 and cfl&0x42==0x42 and len(d)>25:
            try:
                n,p=vs(d,24)
                for _ in range(min(n,64)):
                    f=rid(d[p:p+3]); rk=d[p+3]; p+=4
                    fac.append({'id':'%08X'%f,'name':FACTIONS.get(f,nm(f)),'rank':rk-256 if rk>127 else rk})
            except IndexError: pass
    out['factions_inferred']=fac
    # map markers: REFR change forms whose extra-data list starts with ExtraMapMarker (0x2C) and its flag byte.
    # Flag 3 = on map and fast travel enabled, 1 = on map only (seen, not visited), 0 = not shown. Inferred: Save 5 -> 6 has
    # 3 refs move 1 -> 3 or appear as 3, matching "+3 Locations Discovered" (stat 62, flag-3 count 64 in Save 6).
    # When the change form also has move data (data starts with a worldspace refID), the next 3 floats are x, y, z.
    import re
    mk=[]
    for i,cfl,_,d in by(0):
        m=re.search(rb'[\x04\x08\x0c\x10\x14\x18]\x2c([\x00-\x07])',d[:80])
        if not m: continue
        e={'id':'%08X'%i,'name':nm(i),'flag':m.group(1)[0]}
        if m.start()>=15 and rid(d[0:3]) in (0x3C,):
            x,y,z=struct.unpack_from('<fff',d,3); e['pos']=[round(x),round(y),round(z)]
        mk.append(e)
    out['map_markers_inferred']=mk
    st=out.get('stats',{})
    out['dragon_souls_unspent_derived']=st.get('Dragon Souls Collected',0)-st.get('Words Of Power Unlocked',0)

def unlz4(src):
    out=bytearray(); i=0; L=len(src)
    while i<L:
        t=src[i]; i+=1; ll=t>>4
        if ll==15:
            while True:
                b=src[i]; i+=1; ll+=b
                if b!=255: break
        out+=src[i:i+ll]; i+=ll
        if i>=L: break
        off=src[i]|(src[i+1]<<8); i+=2; ml=t&15
        if ml==15:
            while True:
                b=src[i]; i+=1; ml+=b
                if b!=255: break
        ml+=4; st=len(out)-off
        if off>=ml: out+=out[st:st+ml]
        else:
            for k in range(ml): out.append(out[st+k])
    return bytes(out)

class R:
    def __init__(s,d,p=0): s.d=d; s.p=p
    def u(s,f):
        v=struct.unpack_from('<'+f,s.d,s.p); s.p+=struct.calcsize('<'+f); return v[0] if len(v)==1 else v
    def ws(s):
        n=s.u('H'); v=s.d[s.p:s.p+n].decode('cp1252','replace'); s.p+=n; return v

def parse(path):
    f=open(path,'rb').read(); assert f[:13]==b'TESV_SAVEGAME'
    r=R(f,13); hs=r.u('I'); h={}
    h['version']=r.u('I'); h['saveNumber']=r.u('I'); h['name']=r.ws(); h['level']=r.u('I')
    h['location']=r.ws(); h['playtime']=r.ws(); h['race']=r.ws(); h['sex']=r.u('H')
    h['xp']=r.u('f'); h['xpNeeded']=r.u('f'); ft=r.u('Q')
    h['savedUTC']=str(datetime.datetime(1601,1,1)+datetime.timedelta(microseconds=ft//10))
    w=r.u('I'); ht=r.u('I'); comp=r.u('H')
    h['screenshot_size']=[w,ht]; SHOT=(f[r.p:r.p+w*ht*4],w,ht)
    r.p=17+hs+w*ht*4; ul=r.u('I'); cl=r.u('I'); base=r.p-8
    body=unlz4(f[r.p:r.p+cl]) if comp==2 else f[base+8:]
    assert len(body)==ul
    b=R(body); fv=b.u('B'); b.u('I'); plugins=[b.ws() for _ in range(b.u('B'))]
    light=[b.ws() for _ in range(b.u('H'))] if fv>=78 else []
    flt=[b.u('I') for _ in range(10)]
    def table(off,count):
        b.p=off-base; g={}
        for _ in range(count):
            t=b.u('I'); l=b.u('I'); g[t]=body[b.p:b.p+l]; b.p+=l
        return g
    gd=table(flt[2],flt[6]); gd.update(table(flt[3],flt[7]))
    b.p=flt[0]-base; n=b.u('I'); fids=[b.u('I') for _ in range(n)]
    def rid(x):
        v=(x[0]<<16)|(x[1]<<8)|x[2]; t=v>>22; i=v&0x3FFFFF
        if t==0: return fids[i-1] if 0<i<=len(fids) else 0
        if t==1: return i
        return 0xFF000000|i
    b.p=flt[4]-base; player=None; followers={}; cfs=[]
    for _ in range(flt[9]):
        rr=body[b.p:b.p+3]; b.p+=3; cfl=b.u('I'); ty=b.u('B'); b.u('B')
        sz={0:'B',1:'H',2:'I'}[ty>>6]; l1=b.u(sz); l2=b.u(sz)
        data=body[b.p:b.p+l1]; b.p+=l1
        if ty&63 in KEEP: cfs.append((rid(rr),cfl,ty&63,zlib.decompress(data) if l2 else data))
        if rid(rr)==0x14:
            player=zlib.decompress(data) if l2 else data
        elif ty&63==1:
            dd=zlib.decompress(data) if l2 else data
            if b'\x47\x50\xba' in dd: followers['%08X'%rid(rr)]=dd   # refers to DialogueFollower quest 000750BA
    d=player; out={'header':h,'plugins':plugins,'light':light}
    # misc stats
    m=gd[0]; p=4; stats={}
    for _ in range(struct.unpack_from('<I',m,0)[0]):
        l=struct.unpack_from('<H',m,p)[0]; p+=2; s=m[p:p+l].decode(); p+=l+1
        stats[s]=struct.unpack_from('<i',m,p)[0]; p+=4
    out['stats']={k:v for k,v in stats.items() if v}
    # perks: vsval count of (refID, rank==1-ish) containing the Mage Stone perk
    for p in range(len(d)-200):
        n=d[p]>>2
        if d[p]&3==0 and 5<=n<=63:
            q=p+1; ids=[]
            try:
                for _ in range(n):
                    if d[q+3] not in (1,2,3,4,5): raise ValueError
                    ids.append((rid(d[q:q+3]),d[q+3])); q+=4
            except (ValueError,IndexError): continue
            if any(i==0x000E5F49 for i,_ in ids):
                out['perks']=[PERKS.get(i,'%08X'%i)+('' if rk==1 else ' r%d'%rk) for i,rk in ids]; break
    # added spells: u32 count then refIDs, containing Mage Stone ability and Sparks
    best=None
    for p in range(len(d)-8):
        n=struct.unpack_from('<I',d,p)[0]
        if 20<=n<=200 and p+4+3*n<=len(d):
            ids=[rid(d[p+4+3*i:p+7+3*i]) for i in range(n)]
            if 0x000E5F47 in ids and 0x0002DD2A in ids and not any(i>>24==0xFF for i in ids):
                if best is None or n<len(best): best=ids
    if best: out['spells']=sorted({SPELLS.get(i,'%08X'%i) for i in best})
    # skills
    for p in range(len(d)-170):
        if d[p:p+5]==b'\x01\x06\x00\x00\x00' and d[p+10]==7:
            vals=[struct.unpack_from('<f',d,p+5+9*i)[0] for i in range(18)]
            out.setdefault('skills',[]).append(dict(zip(SKILLS,[round(v) for v in vals])))
    # actor values. Three tables: 9-byte records (sep byte, u32 AV index, float) hold the current values
    # (after damage, e.g. Survival penalties) and the maximum values (base + permanent modifiers such as worn
    # enchantments); 8-byte records (u32 index, float) hold the true base values (level-ups, skill levels).
    AVN={24:'Health',25:'Magicka',26:'Stamina',27:'HealRate',28:'MagickaRate',29:'StaminaRate',32:'CarryWeight'}
    av9=[]
    for p in range(len(d)-30):
        if d[p] in (0,1) and d[p+1:p+5]==b'\x18\0\0\0' and d[p+10:p+14]==b'\x19\0\0\0' and d[p+19:p+23]==b'\x1a\0\0\0':
            av9.append({AVN[i]:round(struct.unpack_from('<f',d,p+5+9*(i-24))[0],2) for i in (24,25,26)})
    if len(av9)>=2: out['attributes']={'current':av9[0],'maximum':av9[1]}
    # base table: records with rising indices; entries at their default (e.g. regen rates) can be left out,
    # so read until the index stops rising. Skills 6-23 and Health/Magicka/Stamina 24-26 have always been present.
    for p in range(len(d)-8*21):
        if all(struct.unpack_from('<I',d,p+8*k)[0]==6+k for k in range(21)):
            vals={}; q=p; last=5
            while q+8<=len(d):
                i,v=struct.unpack_from('<If',d,q)
                if i<=last or i>200: break
                vals[i]=v; last=i; q+=8
            out.setdefault('attributes',{})['base']={AVN[i]:round(vals[i],2) for i in AVN if i in vals}
            out['skills_base']=dict(zip(SKILLS,[round(vals[i]) for i in range(6,24)])); break
    # active effects on the player: 0x03000000, spell/enchantment refID, effect index, u8, 0xA8, float elapsed,
    # float magnitude, float duration, u32 flags, ..., caster+target refIDs (40 00 14 = player), 3 bytes, source item.
    # Flag 0x8000 = inactive (conditions not met, e.g. set bonuses); 0x80 = has conditions.
    ae=[]
    for p in range(len(d)-40):
        if d[p:p+4]==b'\x03\0\0\0' and d[p+9]==0xa8:
            el,mag,dur,fl=struct.unpack_from('<fffI',d,p+10)
            q=d.find(b'\x40\x00\x14\x40\x00\x14',p,p+60)
            src=rid(d[q+9:q+12]) if q>0 else 0
            ae.append({'spell':nm(rid(d[p+4:p+7])),'effect_index':d[p+7],'magnitude':round(mag,3),
                       'active':not fl&0x8000,'flags':'%08X'%fl,'source':nm(src) if src else None})
    out['active_effects']=ae
    # Survival Mode needs (global variables, global data 3). IDs identified from values across saves: inferred.
    g=gd.get(3,b'')
    if g:
        n,p=vs(g,0); gl={}
        for _ in range(n):
            gl[rid(g[p:p+3])]=struct.unpack_from('<f',g,p+3)[0]; p+=7
        out['survival_needs_inferred']={k:round(gl[i],2) for k,i in (('fatigue',0xFE001816),('hunger',0xFE00181A),('cold',0xFE00181B)) if i in gl}
    # favourites
    fv_=gd.get(109,b''); p=0
    if fv_:
        c=fv_[0]>>2; out['favourites']=[SPELLS.get(rid(fv_[1+3*i:4+3*i]),'%08X'%rid(fv_[1+3*i:4+3*i])) for i in range(c)]
    out['inventory']=inventory(d,rid)
    out['follower_quest_actors']={k:inventory(v,rid) for k,v in followers.items()}
    # player-made potions and poisons (global data 4, Created Objects): effect IDs and magnitudes
    c=gd.get(4,b''); p=0; made={}
    try:
        for kind in ('weaponEnch','armourEnch','potion','poison'):
            n,p=vs(c,p); lst=[]
            for _ in range(n):
                r_=rid(c[p:p+3]); p+=7; k,p=vs(c,p); effs=[]
                for _ in range(k):
                    e=rid(c[p:p+3]); mag,dur,area,_pr=struct.unpack_from('<fIIf',c,p+3); p+=19
                    effs.append('%s mag %g dur %ds'%(nm(e),mag,dur))
                lst.append({'id':'%08X'%r_,'effects':effs})
            if lst: made[kind]=lst
    except (IndexError,struct.error): pass
    out['player_made']=made
    extras(out,cfs,gd,rid,SHOT)
    return out

if __name__=='__main__':
    print(json.dumps(parse(sys.argv[1]),indent=1))
