using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace DreamClubZeroDlcTools
{
    // STFS layout reference: Xenia's stfs_xbox.h and stfs_container_device.cc.
    // Read both contiguous and chained files; never extract untrusted paths directly.
    public sealed class StfsPackage
    {
        public uint MediaId, TitleId, Version;
        public readonly Dictionary<string, int[]> FileBlocks = new Dictionary<string, int[]>();
        public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        private byte[] data;
        private int header, tableCopies, totalBlocks, rootLevel, rootCopy;
        private readonly Dictionary<int, byte[]> hashTables = new Dictionary<int, byte[]>();
        private readonly Dictionary<string,int[]> fileRecords = new Dictionary<string,int[]>();

        public static StfsPackage Read(string path)
        {
            var p=new StfsPackage();p.data=File.ReadAllBytes(path);
            if(p.data.Length<24)throw Bad("DLC 헤더가 잘렸습니다.");
            string magic=Encoding.ASCII.GetString(p.data,0,4);
            if((magic!="LIVE" && magic!="PIRS" && magic!="CON ") || p.data.Length<0x400)throw Bad("STFS 형식이 아닙니다.");
            uint headerSize=Be(p.data,0x340);
            if(headerSize<0x400 || headerSize>p.data.Length)throw Bad("헤더 크기가 올바르지 않습니다.");
            p.header=checked((int)((headerSize+4095)&~4095U));
            if(Be(p.data,0x344)!=2 || Be(p.data,0x3A9)!=0 || p.data[0x379]!=0x24)
                throw Bad("DLC STFS 파일이 아닙니다.");
            p.MediaId=Be(p.data,0x354);p.Version=Be(p.data,0x358);p.TitleId=Be(p.data,0x360);
            if(p.TitleId!=0x445007F6)throw Bad("XBOX 360 드림클럽 제로용 DLC가 아닙니다.");
            if(p.header>p.data.Length)throw Bad("헤더 정렬 영역이 잘렸습니다.");
            p.CheckHash(p.data,0x344,p.header-0x344,p.data,0x32C);
            p.tableCopies=(p.data[0x37B]&1)!=0?1:2;p.rootCopy=p.tableCopies==1?0:((p.data[0x37B]>>1)&1);
            p.totalBlocks=checked((int)Be(p.data,0x395));
            if(p.totalBlocks<=0 || p.totalBlocks>0x4AF768)throw Bad("블록 수가 올바르지 않습니다.");
            p.rootLevel=p.totalBlocks>28900?2:p.totalBlocks>170?1:0;
            int count=p.data[0x37C]|(p.data[0x37D]<<8),block=Le24(p.data,0x37E);
            if(count<=0 || count>p.totalBlocks)throw Bad("파일 테이블 크기가 올바르지 않습니다.");
            var used=new HashSet<int>();var names=new List<string>();var directories=new HashSet<int>();
            for(int t=0;t<count;++t)
            {
                if(!used.Add(block))throw Bad("파일 테이블 블록이 반복됩니다.");
                byte[] table=p.DataBlock(block);
                for(int i=0;i<64;++i)
                {
                    int o=i*64,n=table[o+40]&63;
                    if(n==0) { names.Add(null);continue; }
                    if(n>40)throw Bad("파일 이름 길이가 올바르지 않습니다.");
                    string name=Encoding.ASCII.GetString(table,o,n);
                    if(name=="." || name==".." || name.EndsWith(".") || name.EndsWith(" ") ||
                        name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || name.Any(c=>c<32 || c>=127))
                        throw Bad("허용되지 않는 파일 이름입니다.");
                    string stem=Path.GetFileNameWithoutExtension(name).ToUpperInvariant();
                    if(new[]{"CON","PRN","AUX","NUL","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9","LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9"}.Contains(stem))throw Bad("예약된 파일 이름입니다.");
                    int parent=(table[o+50]<<8)|table[o+51];
                    if(parent!=65535)
                    {
                        if(parent>=names.Count || !directories.Contains(parent))throw Bad("상위 폴더 참조가 올바르지 않습니다.");
                        name=names[parent]+"/"+name;
                    }
                    int id=names.Count;names.Add(name);
                    if((table[o+40]&128)!=0) { directories.Add(id);continue; }
                    int length=checked((int)Be(table,o+52)),start=Le24(table,o+47),allocated=Le24(table,o+44);
                    if((length+4095L)/4096>allocated || allocated>p.totalBlocks || length>p.data.Length)throw Bad("파일 크기가 올바르지 않습니다.");
                    byte[] content=new byte[length];int pos=0;var blocks=new List<int>();
                    while(pos<length)
                    {
                        if(!used.Add(start))throw Bad("DLC 파일 블록이 중복되거나 순환합니다.");
                        blocks.Add(start);byte[] bytes=p.DataBlock(start);int take=Math.Min(4096,length-pos);
                        Buffer.BlockCopy(bytes,0,content,pos,take);pos+=take;
                        start=p.NextBlock(start);
                    }
                    if(length!=0 && start!=0xFFFFFF)throw Bad("파일 블록 체인 길이가 다릅니다.");
                    if(p.Files.ContainsKey(name))throw Bad("중복된 파일 경로입니다.");
                    p.Files.Add(name,content);p.FileBlocks.Add(name,blocks.ToArray());
                    p.fileRecords.Add(name,new[]{block,o});
                }
                block=p.NextBlock(block);
            }
            if(block!=0xFFFFFF)throw Bad("파일 테이블 체인 길이가 다릅니다.");
            
            return p;
        }

        private byte[] DataBlock(int block)
        {
            if(block<0 || block>=totalBlocks)throw Bad("블록 위치가 범위를 벗어났습니다.");
            long physical=PhysicalDataBlock(block);
            byte[] result=ReadBlock(physical);
            byte[] hash=HashTable(block,0);
            CheckHash(result,0,4096,hash,(block%170)*24);
            if((hash[(block%170)*24+20]&0x80)==0)throw Bad("사용되지 않는 블록입니다.");
            return result;
        }
        private long PhysicalDataBlock(int block)
        {
            long physical=block,span=170;
            for(int level=0;level<3;++level)
            {
                physical+=((block+span)/span)*tableCopies;
                if(block<span)break;span*=170;
            }
            return physical;
        }

        public byte[] Rebuild(IDictionary<string,byte[]> replacements, IDictionary<int,byte[]> headerStrings)
        {
            if(tableCopies!=1 || Encoding.ASCII.GetString(data,0,4)!="LIVE")
                throw Bad("검증한 단일 해시 테이블 LIVE DLC만 기록할 수 있습니다.");
            var blocks=new List<byte[]>();
            var leafEntries=new List<byte[]>();
            for(int b=0;b<totalBlocks;++b)
            {
                blocks.Add(ReadBlock(PhysicalDataBlock(b)));
                byte[] entry=new byte[24];Buffer.BlockCopy(HashTable(b,0),(b%170)*24,entry,0,24);leafEntries.Add(entry);
            }
            foreach(var replacement in replacements)
            {
                if(!Files.ContainsKey(replacement.Key))throw Bad("없는 내부 파일입니다.");
                byte[] content=replacement.Value;
                var chain=new List<int>(FileBlocks[replacement.Key]);
                int required=(content.Length+4095)/4096;
                // Retain allocated blocks when shortening; only the recorded length
                // and chain are changed. Existing untranslated data stays untouched.
                while(chain.Count<required)
                {
                    chain.Add(blocks.Count);blocks.Add(new byte[4096]);leafEntries.Add(new byte[24]);
                }
                for(int i=0;i<chain.Count;++i)
                {
                    int b=chain[i];Array.Clear(blocks[b],0,4096);
                    int take=Math.Min(4096,Math.Max(0,content.Length-i*4096));
                    if(take>0)Buffer.BlockCopy(content,i*4096,blocks[b],0,take);
                    leafEntries[b][20]=i<required?(byte)0x80:(byte)0x40;
                    int next=i+1<required?chain[i+1]:0xFFFFFF;
                    leafEntries[b][21]=(byte)(next>>16);leafEntries[b][22]=(byte)(next>>8);leafEntries[b][23]=(byte)next;
                }
                int[] record=fileRecords[replacement.Key];byte[] table=blocks[record[0]];int o=record[1];
                table[o+40]&=0xBF; // the grown chain may be non-contiguous
                PutLe24(table,o+41,required);PutLe24(table,o+44,required);
                PutLe24(table,o+47,required==0?0xFFFFFF:chain[0]);PutBe(table,o+52,(uint)content.Length);
            }
            int count=blocks.Count;
            if(count>0x4AF768)throw Bad("STFS 최대 블록 수를 초과했습니다.");
            int level=count>28900?2:count>170?1:0;
            int length=checked(header+((int)PhysicalDataBlock(count-1)+1)*4096);
            byte[] output=new byte[length];Buffer.BlockCopy(data,0,output,0,header);
            foreach(var text in headerStrings)
            {
                if(text.Key<0x411 || text.Key>=0x1611 || (text.Key-0x411)%256!=0 || text.Value.Length>254 || text.Value.Length%2!=0)
                    throw Bad("메타데이터 문자열 범위가 올바르지 않습니다.");
                Array.Clear(output,text.Key,256);Buffer.BlockCopy(text.Value,0,output,text.Key,text.Value.Length);
            }
            PutBe(output,0x395,(uint)count);
            PutBe(output,0x399,(uint)leafEntries.Count(e=>(e[20]&0x80)==0));
            var tables=new Dictionary<int,byte[]>();
            using(var hash=SHA1.Create())
            {
                for(int b=0;b<count;++b)
                {
                    Buffer.BlockCopy(blocks[b],0,output,checked(header+(int)PhysicalDataBlock(b)*4096),4096);
                    Buffer.BlockCopy(hash.ComputeHash(blocks[b]),0,leafEntries[b],0,20);
                    int physical=HashPhysicalSingleCopy(b,0);byte[] table;
                    if(!tables.TryGetValue(physical,out table)){table=new byte[4096];tables.Add(physical,table);}
                    Buffer.BlockCopy(leafEntries[b],0,table,(b%170)*24,24);
                }
                for(int l=0;l<=level;++l)
                {
                    int span=l==0?170:l==1?28900:4913000;
                    for(int b=0;b<count;b+=span)
                    {
                        int physical=HashPhysicalSingleCopy(b,l);byte[] table=tables[physical];
                        // Parent tables count covered logical blocks (big endian).
                        if(l>0)PutBe(table,0xFF0,(uint)Math.Min(span,count-b));
                        Buffer.BlockCopy(table,0,output,header+physical*4096,4096);
                        byte[] digest=hash.ComputeHash(table);
                        if(l==level)Buffer.BlockCopy(digest,0,output,0x381,20);
                        else
                        {
                            int parent=HashPhysicalSingleCopy(b,l+1);byte[] parentTable;
                            if(!tables.TryGetValue(parent,out parentTable)){parentTable=new byte[4096];tables.Add(parent,parentTable);}
                            int at=((b/span)%170)*24;
                            Buffer.BlockCopy(digest,0,parentTable,at,20);
                            PutBe(parentTable,at+20,(uint)leafEntries.Skip(b).Take(span).Count(e=>(e[20]&0x80)==0));
                        }
                    }
                }
                // LIVE originals count the complete data/hash area after the header.
                ulong size=(ulong)(output.Length-header);
                PutBe(output,0x34C,(uint)(size>>32));PutBe(output,0x350,(uint)size);
                Buffer.BlockCopy(hash.ComputeHash(output,0x344,header-0x344),0,output,0x32C,20);
            }
            return output;
        }
        private static void PutBe(byte[] b,int o,uint n){b[o]=(byte)(n>>24);b[o+1]=(byte)(n>>16);b[o+2]=(byte)(n>>8);b[o+3]=(byte)n;}
        private static void PutLe24(byte[] b,int o,int n){b[o]=(byte)n;b[o+1]=(byte)(n>>8);b[o+2]=(byte)(n>>16);}
        private static void PutLe32(byte[] b,int o,uint n){b[o]=(byte)n;b[o+1]=(byte)(n>>8);b[o+2]=(byte)(n>>16);b[o+3]=(byte)(n>>24);}

        // Stage-1 feasibility probe only. It deliberately cannot grow files,
        // allocate blocks or produce a new signature. Not a release packer.
        public byte[] ProbeSameSize(IDictionary<string, byte[]> replacements)
        {
            if(tableCopies!=1)throw Bad("시험 기록기는 단일 해시 테이블 사본만 지원합니다.");
            byte[] output=(byte[])data.Clone();
            var changed=new HashSet<int>();
            foreach(var item in replacements)
            {
                byte[] original;
                if(!Files.TryGetValue(item.Key,out original) || original.Length!=item.Value.Length)
                    throw Bad("시험 기록기에서 파일 길이를 변경할 수 없습니다.");
                int position=0;
                foreach(int block in FileBlocks[item.Key])
                {
                    int count=Math.Min(4096,item.Value.Length-position);
                    Buffer.BlockCopy(item.Value,position,output,checked(header+(int)PhysicalDataBlock(block)*4096),count);
                    changed.Add(block);position+=count;
                }
            }
            // Work on copies: the parsed source and cached hashes remain immutable.
            var pending=new Dictionary<int,byte[]>();
            using(var hash=SHA1.Create())
            {
                foreach(int block in changed)
                {
                    int physical=HashPhysicalSingleCopy(block,0);byte[] table;
                    if(!pending.TryGetValue(physical,out table))
                    { table=(byte[])HashTable(block,0).Clone();pending.Add(physical,table); }
                    byte[] digest=hash.ComputeHash(output,checked(header+(int)PhysicalDataBlock(block)*4096),4096);
                    Buffer.BlockCopy(digest,0,table,(block%170)*24,20);
                }
                for(int level=0;level<=rootLevel;++level)
                {
                    int span=level==0?170:level==1?28900:4913000;
                    foreach(int representative in changed.Select(b=>(b/span)*span).Distinct())
                    {
                        int physical=HashPhysicalSingleCopy(representative,level);
                        byte[] table=pending[physical];
                        Buffer.BlockCopy(table,0,output,header+physical*4096,4096);
                        byte[] digest=hash.ComputeHash(table);
                        if(level==rootLevel)Buffer.BlockCopy(digest,0,output,0x381,20);
                        else
                        {
                            int parent=HashPhysicalSingleCopy(representative,level+1);byte[] parentTable;
                            if(!pending.TryGetValue(parent,out parentTable))
                            { parentTable=(byte[])HashTable(representative,level+1).Clone();pending.Add(parent,parentTable); }
                            Buffer.BlockCopy(digest,0,parentTable,((representative/span)%170)*24,20);
                        }
                    }
                }
                byte[] headerHash=hash.ComputeHash(output,0x344,header-0x344);
                Buffer.BlockCopy(headerHash,0,output,0x32C,20);
            }
            return output;
        }
        private int HashPhysicalSingleCopy(int block,int level)
        {
            if(level==2)return 29071;
            if(level==1)return block<28900?171:(block/28900)*29071+1;
            if(block<170)return 0;
            return (block/170)*171+(block/28900)+1+(block>=28900?1:0);
        }
        private int NextBlock(int block)
        {
            byte[] hash=HashTable(block,0);int o=(block%170)*24+21;
            return (hash[o]<<16)|(hash[o+1]<<8)|hash[o+2];
        }
        private byte[] HashTable(int block,int level)
        {
            int step0=170+tableCopies,step1=28900+171*tableCopies;
            int physical;
            if(level==2)physical=step1;
            else if(level==1)physical=block<28900?step0:(block/28900)*step1+tableCopies;
            else if(block<170)physical=0;
            else physical=(block/170)*step0+((block/28900)+1)*tableCopies+(block>=28900?tableCopies:0);
            byte[] expected;int hashOffset,copy;
            if(level==rootLevel) { expected=data;hashOffset=0x381;copy=rootCopy; }
            else
            {
                expected=HashTable(block,level+1);
                int divisor=level==0?170:28900;hashOffset=((block/divisor)%170)*24;
                copy=tableCopies==1?0:((expected[hashOffset+20]>>6)&1);
            }
            physical+=copy;byte[] table;
            if(!hashTables.TryGetValue(physical,out table))
            {
                table=ReadBlock(physical);CheckHash(table,0,4096,expected,hashOffset);hashTables.Add(physical,table);
            }
            return table;
        }
        private byte[] ReadBlock(long physical)
        {
            long start=header+physical*4096;
            if(start<0 || start+4096>data.Length)throw Bad("블록 데이터가 잘렸습니다.");
            byte[] result=new byte[4096];Buffer.BlockCopy(data,(int)start,result,0,4096);return result;
        }
        private void CheckHash(byte[] bytes,int start,int length,byte[] expected,int offset)
        {
            using(var hash=SHA1.Create())
                if(!hash.ComputeHash(bytes,start,length).SequenceEqual(expected.Skip(offset).Take(20)))throw Bad("DLC 무결성 검증에 실패했습니다.");
        }
        private static uint Be(byte[] b,int o) { return ((uint)b[o]<<24)|((uint)b[o+1]<<16)|((uint)b[o+2]<<8)|b[o+3]; }
        private static int Le24(byte[] b,int o) { return b[o]|(b[o+1]<<8)|(b[o+2]<<16); }
        private static InvalidDataException Bad(string message) { return new InvalidDataException("DLC 파일: "+message); }
    }
}
