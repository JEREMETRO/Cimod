"""Exact reversible FMOD quotient repair for the reviewed x86/x64 Players.

The ceiling quotient is unsigned 64-bit. Compare its full width before using
the bounded uint32 output chunk. Both original Players compare only its low
word, allowing 0x1c00000000 to become a zero-length infinite mixing loop.
"""
import hashlib
import struct

# Original game, original Unity64 Player, and the same Player with game icons.
_HASHES={
    32:{'bbcea336bc52977d7e5938df133bd26cf128161debeae527661395c0fa414e99'},
    64:{'7236d5923b9be6fd4ee460971ce63ad04a6697d4c36e3fd79d9726ab4b1bd4a7',
        '69524a8ccf55bb0a85aeb8052f8c513c1b9912f8d5bdda5ad6603b0576b8cc79'},
}
_BLOCKS={
    32:(0x565857,
        bytes.fromhex('3b45f8 7725 807dff00 c745e002000000 8bf8 7416 8b963c010000 83baa000000000 7407 c745e003000000'),
        bytes.fromhex('85d2 7526 3b45f8 7721 807dff00 c645e002 8bf8 7415 8b963c010000 83baa000000000 7406 c645e003 9090')),
    64:(0x797a0c,
        bytes.fromhex('8b45cf 413bc2 7725 41bc02000000'),
        bytes.fromhex('488b45cf 493bc2 7724 41b402 9090')),
}

def _sha(data):return hashlib.sha256(data).hexdigest()

def _identity(data):
    import pefile
    try:
        pe=pefile.PE(data=data,fast_load=True)
        try:
            bits={0x14c:32,0x8664:64}[pe.FILE_HEADER.Machine]
            rva,old,new=_BLOCKS[bits];offset=pe.get_offset_from_rva(rva)
        finally:pe.close()
    except (ValueError,KeyError,struct.error,pefile.PEFormatError) as error:
        raise ValueError('Unsupported audio Player identity') from error
    actual=data[offset:offset+len(old)]
    if actual==old and _sha(data) in _HASHES[bits]:return offset,old,new,False
    if actual==new:
        restored=data[:offset]+old+data[offset+len(old):]
        if _sha(restored) in _HASHES[bits]:return offset,old,new,True
    raise ValueError('Unsupported or modified audio Player identity')

def patch(data):
    """Repair only the reviewed code block; repeated installation is exact."""
    offset,old,new,enabled=_identity(data)
    return data if enabled else data[:offset]+new+data[offset+len(old):]

def unpatch(data):
    """Restore the exact accepted input, including its existing icon variant."""
    offset,old,new,enabled=_identity(data)
    return data[:offset]+old+data[offset+len(new):] if enabled else data

def is_patched(data):return _identity(data)[3]
