"""Reproduce the measured low-address JIT allocator patch for one Unity Mono."""
import hashlib,struct

SOURCE_SHA256='9fb5f6c7e348b3e09e50866080e890ea30ab96fb97bf353bf3764f1abaf1d9a6'

def patch(original):
    import pefile
    if hashlib.sha256(original).hexdigest()!=SOURCE_SHA256:
        raise ValueError('Mono运行组件版本不匹配。')
    p=pefile.PE(data=original);call=0xAEE0;off=p.get_offset_from_rva(call)
    if original[off:off+5]!=bytes.fromhex('e8 13 3a 00 00'):raise ValueError('Mono代码位置不匹配。')
    imports={i.name:i.address-p.OPTIONAL_HEADER.ImageBase for d in p.DIRECTORY_ENTRY_IMPORT for i in d.imports};iat=imports[b'VirtualAlloc']
    align=lambda n,a:(n+a-1)//a*a
    rva=align(p.OPTIONAL_HEADER.SizeOfImage,p.OPTIONAL_HEADER.SectionAlignment);raw=align(len(original),p.OPTIONAL_HEADER.FileAlignment)
    header=p.sections[-1].get_file_offset()+40
    if header+40>p.OPTIONAL_HEADER.SizeOfHeaders:raise ValueError('Mono节表位置不匹配。')
    code=bytearray();labels={};fixups=[]
    def emit(b):code.extend(b)
    def label(n):labels[n]=len(code)
    def branch(n,opcode):emit(opcode);fixups.append((len(code),n));emit(b'\0'*4)
    def virtual_alloc():emit(bytes.fromhex('ff 15'));emit(struct.pack('<i',iat-rva-len(code)-4))
    emit(bytes.fromhex('53 56 57 41 54 41 55 41 56 41 57 48 83 ec 20 48 89 d6'))
    emit(bytes.fromhex('4c 8d 25'));fixups.append((len(code),'data'));emit(b'\0'*4)
    label('lock');emit(bytes.fromhex('b8 01 00 00 00 41 87 04 24 85 c0'));branch('locked',b'\x0f\x84');emit(bytes.fromhex('f3 90'));branch('lock',b'\xe9')
    label('locked');emit(bytes.fromhex('41 83 7c 24 04 00'));branch('ready',b'\x0f\x85')
    emit(bytes.fromhex('45 31 ed bb 00 00 01 00'))
    label('reserve');emit(bytes.fromhex('48 8d 83 00 00 10 00 48 3d 00 00 ff 7f'));branch('reserved',b'\x0f\x87')
    emit(bytes.fromhex('48 89 d9 ba 00 00 10 00 41 b8 00 20 00 00 41 b9 01 00 00 00'));virtual_alloc()
    emit(bytes.fromhex('48 85 c0'));branch('reserve_skip',b'\x0f\x84')
    emit(bytes.fromhex('4b 89 44 ec 10 41 ff c5 41 83 fd 40'));branch('reserved',b'\x0f\x83')
    emit(bytes.fromhex('48 81 c3 00 00 10 00'));branch('reserve',b'\xe9')
    label('reserve_skip');emit(bytes.fromhex('48 81 c3 00 00 01 00'));branch('reserve',b'\xe9')
    label('reserved');emit(bytes.fromhex('45 89 6c 24 08 41 c7 44 24 04 01 00 00 00'))
    label('ready');emit(bytes.fromhex('48 81 fe 00 00 10 00'));branch('fallback',b'\x0f\x87')
    emit(bytes.fromhex('41 8b 44 24 0c 41 3b 44 24 08'));branch('fallback',b'\x0f\x83')
    emit(bytes.fromhex('41 ff 44 24 0c 49 8b 5c c4 10 48 89 d9 48 89 f2 41 b8 00 10 00 00 41 b9 40 00 00 00'));virtual_alloc();branch('done',b'\xe9')
    label('fallback');emit(bytes.fromhex('bb 00 00 01 00'))
    label('scan');emit(bytes.fromhex('48 8d 04 33 48 3d 00 00 ff 7f'));branch('fail',b'\x0f\x87')
    emit(bytes.fromhex('48 89 d9 48 89 f2 41 b8 00 30 00 00 41 b9 40 00 00 00'));virtual_alloc()
    emit(bytes.fromhex('48 85 c0'));branch('done',b'\x0f\x85');emit(bytes.fromhex('48 81 c3 00 00 01 00'));branch('scan',b'\xe9')
    label('fail');emit(bytes.fromhex('31 c0'))
    label('done');emit(bytes.fromhex('41 c7 04 24 00 00 00 00 48 83 c4 20 41 5f 41 5e 41 5d 41 5c 5f 5e 5b c3'))
    while len(code)%16:emit(b'\x90')
    label('data');emit(bytes(16+64*8))
    for at,n in fixups:code[at:at+4]=struct.pack('<i',labels[n]-at-4)
    data=bytearray(original);data.extend(b'\0'*(raw-len(data)));rawsize=align(len(code),p.OPTIONAL_HEADER.FileAlignment);data.extend(code);data.extend(b'\0'*(rawsize-len(code)))
    data[header:header+40]=struct.pack('<8sIIIIIIHHI',b'.jitpool',len(code),rva,rawsize,raw,0,0,0,0,0xe0000060)
    struct.pack_into('<H',data,p.FILE_HEADER.get_field_absolute_offset('NumberOfSections'),len(p.sections)+1)
    struct.pack_into('<I',data,p.OPTIONAL_HEADER.get_field_absolute_offset('SizeOfImage'),align(rva+len(code),p.OPTIONAL_HEADER.SectionAlignment))
    struct.pack_into('<i',data,off+1,rva-call-5)
    return bytes(data)
