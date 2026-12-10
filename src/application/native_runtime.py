"""Verified reversible native runtime transactions; never writes managed gameplay DLLs."""
from contextlib import contextmanager
from pathlib import Path, PurePosixPath
import ctypes
import hashlib
import json
import os
import shutil
import struct
import uuid

from native.runtime64_legacy import LEGACY_MANIFESTS

_AMD64_PATHS=('CIM2.exe','CIM2_Data/Mono/mono.dll','CIM2_Data/Plugins/SteamworksNative.dll','steam_api64.dll')


class NativeRuntimeError(RuntimeError):
    def __init__(self,message,*,file_state='unchanged',recovery_path=None):
        super().__init__(message)
        self.file_state=file_state
        self.recovery_path=str(recovery_path) if recovery_path is not None else None


def _sha(path):
    digest=hashlib.sha256()
    with path.open('rb') as source:
        for chunk in iter(lambda:source.read(1024*1024),b''):digest.update(chunk)
    return digest.hexdigest()


def _architecture(path):
    try:
        with path.open('rb') as source:
            head=source.read(64)
            if len(head)!=64 or head[:2]!=b'MZ':raise ValueError('DOS header')
            offset=struct.unpack_from('<I',head,60)[0]
            if offset<64 or offset>16*1024*1024:raise ValueError('PE offset')
            source.seek(offset);pe=source.read(6)
            if len(pe)!=6 or pe[:4]!=b'PE\0\0':raise ValueError('PE header')
            machine=struct.unpack_from('<H',pe,4)[0]
            if machine==0x14c:return 32
            if machine==0x8664:return 64
            raise ValueError('machine')
    except (OSError,ValueError,struct.error) as error:
        raise NativeRuntimeError('无法识别游戏运行程序架构：'+str(path)) from error


def _relative(value):
    if not isinstance(value,str) or not value or '\\' in value or ':' in value or '\x00' in value:
        raise NativeRuntimeError('运行时文件路径无效。')
    parts=PurePosixPath(value).parts
    devices={'CON','PRN','AUX','NUL',*(f'COM{i}' for i in range(1,10)),*(f'LPT{i}' for i in range(1,10))}
    if value.startswith('/') or any(p in ('','.','..') or p.endswith((' ','.')) or any(c in p for c in '<>"|?*') or p.split('.')[0].upper() in devices for p in parts) or '/'.join(parts)!=value:
        raise NativeRuntimeError('运行时文件路径无效。')
    exact={'CIM2.exe','CIM2_Data/Managed/UnityEngine.dll','CIM2_Data/Plugins/SteamworksNative.dll',
           'Plugins/steam_api.dll','CIM2_Data/Plugins/steam_api.dll','steam_api64.dll','sdkencryptedappticket64.dll','SteamEncryptedAppTicket64.dll',
           'Plugins/sdkencryptedappticket.dll','CIM2_Data/Plugins/sdkencryptedappticket.dll'}
    if value not in exact and not (value.startswith('CIM2_Data/Mono/') or value.startswith('CIM2_Data/Resources/')):
        raise NativeRuntimeError('运行时清单包含未授权文件：'+value)
    return value


def _safe_path(root,relative):
    relative=_relative(relative);root=Path(root).resolve();target=root.joinpath(*relative.split('/'))
    cursor=root
    for part in relative.split('/'):
        cursor=cursor/part
        if cursor.exists() or cursor.is_symlink():
            info=cursor.lstat()
            if cursor.is_symlink() or getattr(info,'st_file_attributes',0)&0x400:
                raise NativeRuntimeError('运行时路径包含链接或重解析点：'+str(cursor))
    try:target.resolve().relative_to(root)
    except ValueError:raise NativeRuntimeError('运行时路径越界。') from None
    return target


def _recovery_path(root,target):
    """Check backup storage too: parent links cannot redirect recovery writes."""
    root=Path(root).resolve();target=Path(target).absolute()
    try:relative=target.relative_to(root)
    except ValueError:raise NativeRuntimeError('运行时恢复路径越界。') from None
    if '..' in relative.parts:raise NativeRuntimeError('运行时恢复路径越界。')
    cursor=root
    for part in relative.parts:
        cursor=cursor/part
        if cursor.exists() or cursor.is_symlink():
            info=cursor.lstat()
            if cursor.is_symlink() or getattr(info,'st_file_attributes',0)&0x400:raise NativeRuntimeError('运行时恢复路径包含链接或重解析点。')
    return target


def _running_game(executable):
    """Match the full image path, using Windows APIs without optional packages."""
    if os.name!='nt':return False
    from ctypes import wintypes
    class Entry(ctypes.Structure):
        _fields_=[('dwSize',wintypes.DWORD),('cntUsage',wintypes.DWORD),('th32ProcessID',wintypes.DWORD),
                  ('th32DefaultHeapID',ctypes.c_size_t),('th32ModuleID',wintypes.DWORD),('cntThreads',wintypes.DWORD),
                  ('th32ParentProcessID',wintypes.DWORD),('pcPriClassBase',wintypes.LONG),('dwFlags',wintypes.DWORD),('szExeFile',wintypes.WCHAR*260)]
    kernel=ctypes.WinDLL('kernel32',use_last_error=True)
    kernel.CreateToolhelp32Snapshot.argtypes=[wintypes.DWORD,wintypes.DWORD];kernel.CreateToolhelp32Snapshot.restype=wintypes.HANDLE
    kernel.Process32FirstW.argtypes=[wintypes.HANDLE,ctypes.POINTER(Entry)];kernel.Process32NextW.argtypes=kernel.Process32FirstW.argtypes
    kernel.OpenProcess.argtypes=[wintypes.DWORD,wintypes.BOOL,wintypes.DWORD];kernel.OpenProcess.restype=wintypes.HANDLE
    kernel.QueryFullProcessImageNameW.argtypes=[wintypes.HANDLE,wintypes.DWORD,wintypes.LPWSTR,ctypes.POINTER(wintypes.DWORD)]
    kernel.CloseHandle.argtypes=[wintypes.HANDLE]
    snapshot=kernel.CreateToolhelp32Snapshot(2,0)
    if snapshot==ctypes.c_void_p(-1).value:raise NativeRuntimeError('无法检查游戏进程状态。')
    try:
        entry=Entry();entry.dwSize=ctypes.sizeof(entry);more=kernel.Process32FirstW(snapshot,ctypes.byref(entry))
        while more:
            if entry.szExeFile.casefold()==executable.name.casefold():
                handle=kernel.OpenProcess(0x1000,False,entry.th32ProcessID)
                if not handle:return True
                try:
                    buffer=ctypes.create_unicode_buffer(32768);size=wintypes.DWORD(len(buffer))
                    if not kernel.QueryFullProcessImageNameW(handle,0,buffer,ctypes.byref(size)):return True
                    if os.path.normcase(os.path.realpath(buffer.value))==os.path.normcase(str(executable.resolve())):return True
                finally:kernel.CloseHandle(handle)
            more=kernel.Process32NextW(snapshot,ctypes.byref(entry))
        return False
    finally:kernel.CloseHandle(snapshot)


class NativeRuntimeManager:
    def __init__(self,game_dll,payload_root,backup_root,manifest_hash,*,running_check=None):
        self.game_dll=Path(game_dll).resolve();self.payload_root=Path(payload_root).resolve();self.backup_root=Path(backup_root).resolve()
        self.manifest_hash=str(manifest_hash or '').lower();self.running_check=running_check or _running_game
        parts=tuple(p.casefold() for p in self.game_dll.parts[-3:])
        self.game_root=self.game_dll.parents[2] if parts==('cim2_data','managed','assembly-csharp.dll') else None
        key=hashlib.sha256(os.path.normcase(str(self.game_root)).encode()).hexdigest()[:24]
        self.recovery_root=self.backup_root/'runtime'/key
        self.baseline_path=self.recovery_root/('baseline-'+self.manifest_hash)
        # A new payload must reuse the original32 backup made by a known older
        # recipe. Never snapshot an installed64 runtime as the original baseline.
        if not (self.baseline_path/'record.json').is_file():
            for identity in LEGACY_MANIFESTS:
                candidate=self.recovery_root/('baseline-'+identity)
                if (candidate/'record.json').is_file():
                    self.baseline_path=candidate
                    break

    def _is_game(self):
        return self.game_root is not None and self.game_dll.is_file() and (self.game_root/'CIM2.exe').is_file()

    def _manifest(self,required=False):
        path=self.payload_root/'manifest.json'
        if not path.is_file():
            # Retain the pinned recipe independently of optional source assets,
            # so a later app restart can still verify64 and restore original32.
            path=_recovery_path(self.backup_root,self.recovery_root/'manifests'/(self.manifest_hash+'.json'))
            if not path.is_file():
                if required:raise NativeRuntimeError('64位运行文件尚未准备。')
                return None
        if len(self.manifest_hash)!=64 or any(c not in '0123456789abcdef' for c in self.manifest_hash) or _sha(path)!=self.manifest_hash:
            raise NativeRuntimeError('64位运行文件清单校验失败。')
        try:data=json.loads(path.read_text(encoding='utf-8'))
        except (OSError,ValueError) as error:raise NativeRuntimeError('64位运行文件清单损坏。') from error
        if data.get('schema_version',data.get('schema'))!=1 or not isinstance(data.get('files'),list):raise NativeRuntimeError('64位运行文件清单版本无效。')
        entries=[];seen=set()
        for raw in data['files']:
            if not isinstance(raw,dict):raise NativeRuntimeError('64位运行文件条目无效。')
            name=_relative(raw.get('path'));key=name.casefold()
            if key in seen:raise NativeRuntimeError('64位运行文件路径重复。')
            seen.add(key);action=raw.get('action')
            if action not in ('write','remove'):raise NativeRuntimeError('64位运行文件操作无效。')
            digest=raw.get('sha256');size=raw.get('size')
            if action=='write' and (not isinstance(digest,str) or len(digest)!=64 or any(c not in '0123456789abcdef' for c in digest) or type(size) is not int or size<0):raise NativeRuntimeError('64位运行文件摘要无效。')
            entries.append(dict(path=name,action=action,sha256=digest,size=size))
        writes={e['path'] for e in entries if e['action']=='write'}
        if not set(_AMD64_PATHS).issubset(writes):raise NativeRuntimeError('64位运行清单缺少游戏、Mono或Steam运行文件。')
        return sorted(entries,key=lambda e:e['path'])

    def _observe(self,paths):
        rows=[]
        for name in paths:
            path=_safe_path(self.game_root,name)
            if path.exists() and not path.is_file():raise NativeRuntimeError('运行时目标不是普通文件：'+name)
            exists=path.is_file();rows.append(dict(path=name,exists=exists,sha256=_sha(path) if exists else None,size=path.stat().st_size if exists else 0))
        return rows

    @staticmethod
    def _matches(observed,desired):
        def normalized(rows):return {e['path']:(e['exists'],e['sha256'] if e['exists'] else None,e['size'] if e['exists'] else 0) for e in rows}
        return normalized(observed)==normalized(desired)

    def _desired64(self,entries):
        return [dict(path=e['path'],exists=e['action']=='write',sha256=e['sha256'] if e['action']=='write' else None,size=e['size'] if e['action']=='write' else 0,source=str(_safe_path(self.payload_root/'files',e['path']))) for e in entries]

    def _load_record(self,directory):
        directory=_recovery_path(self.backup_root,directory)
        try:directory.relative_to(self.recovery_root)
        except ValueError:raise NativeRuntimeError('运行时恢复记录不属于当前游戏。') from None
        try:record=json.loads((directory/'record.json').read_text(encoding='utf-8'))
        except (OSError,ValueError) as error:raise NativeRuntimeError('运行时恢复记录缺失或损坏。',recovery_path=directory) from error
        recorded_root=record.get('game_root')
        if record.get('schema_version')!=1 or not isinstance(recorded_root,str) or os.path.normcase(recorded_root)!=os.path.normcase(str(self.game_root)) or record.get('manifest_sha256') not in {self.manifest_hash,*LEGACY_MANIFESTS} or not isinstance(record.get('files'),list):raise NativeRuntimeError('运行时恢复记录身份不匹配。',recovery_path=directory)
        rows=[];seen=set()
        for raw in record['files']:
            name=_relative(raw.get('path'))
            if name.casefold() in seen or type(raw.get('exists')) is not bool:raise NativeRuntimeError('运行时恢复记录条目无效。')
            seen.add(name.casefold());row=dict(raw,path=name)
            if row['exists']:
                digest=row.get('sha256');size=row.get('size')
                if not isinstance(digest,str) or len(digest)!=64 or any(c not in '0123456789abcdef' for c in digest) or type(size) is not int or size<0:raise NativeRuntimeError('运行时恢复文件摘要无效。')
                source=_recovery_path(self.backup_root,self.recovery_root/'objects'/digest)
                if not source.is_file() or source.is_symlink() or source.stat().st_size!=size or _sha(source)!=digest:raise NativeRuntimeError('运行时恢复文件校验失败。',recovery_path=directory)
                row['source']=str(source)
            else:row.update(sha256=None,size=0)
            rows.append(row)
        identity=record['manifest_sha256']
        recipe=self._manifest(required=True) if identity==self.manifest_hash else LEGACY_MANIFESTS[identity]
        if {r['path'] for r in rows}!={r['path'] for r in recipe}:
            raise NativeRuntimeError('运行时恢复文件集合不匹配。',recovery_path=directory)
        executable=next((r for r in rows if r['path']=='CIM2.exe' and r['exists']),None)
        if executable is None:raise NativeRuntimeError('运行时恢复记录缺少游戏程序。')
        enabled=_architecture(Path(executable['source']))==64
        if enabled:
            recipes=[self._recipe_state(self._manifest(required=True))]
            recipes.extend(self._recipe_state(entries) for entries in LEGACY_MANIFESTS.values())
            if not any(self._matches(rows,desired) for desired in recipes):
                raise NativeRuntimeError('运行时恢复记录身份不匹配。',recovery_path=directory)
        else:
            actual=Path(executable['source']).read_bytes()
            canonical=self._audio_transform(actual,False)
            if directory.name.startswith('baseline-') and canonical!=actual:
                raise NativeRuntimeError('运行时恢复记录身份不匹配。',recovery_path=directory)
        return dict(files=rows,enabled=enabled)

    def _inspect_state(self):
        if not self._is_game():return False,None,None
        architecture=_architecture(self.game_root/'CIM2.exe');manifest=self._manifest(required=architecture==64)
        if manifest is None:return False,None,None
        observed=self._observe([e['path'] for e in manifest])
        if architecture==64:
            recipes=[self._desired64(manifest)]
            recipes.extend(self._recipe_state(entries) for entries in LEGACY_MANIFESTS.values())
            if not any(self._matches(observed,desired) for desired in recipes):
                raise NativeRuntimeError('已安装的64位运行文件校验失败。')
            if any(_architecture(_safe_path(self.game_root,name))!=64 for name in _AMD64_PATHS):raise NativeRuntimeError('已安装的64位原生文件架构不正确。')
            return True,manifest,observed
        if (self.baseline_path/'record.json').exists():
            baseline=self._load_record(self.baseline_path)
            if baseline['enabled']:
                raise NativeRuntimeError('运行时恢复记录身份不匹配。')
            if not self._matches(observed,baseline['files']):
                if not self._matches(observed,self._audio_rows(baseline['files'],True)):
                    raise NativeRuntimeError('已安装的32位运行文件与恢复记录不一致。')
        return False,manifest,observed

    def inspect(self):return self._inspect_state()[0]

    def target_paths(self):
        if not self._is_game():return ()
        manifest=self._manifest()
        return tuple(_safe_path(self.game_root,e['path']) for e in manifest) if manifest is not None else ()

    def backup_target_paths(self,snapshot):
        record=self._load_record(snapshot)
        return tuple(_safe_path(self.game_root,e['path']) for e in record['files'])

    def identity_digest(self):
        """Hash actual managed native files/absences without creating recovery folders."""
        if not self._is_game():return None
        manifest=self._manifest()
        if manifest is not None:paths={e['path'] for e in manifest}
        else:
            paths={'CIM2.exe','CIM2_Data/Managed/UnityEngine.dll','CIM2_Data/Plugins/SteamworksNative.dll','Plugins/steam_api.dll','CIM2_Data/Plugins/steam_api.dll','steam_api64.dll','sdkencryptedappticket64.dll','SteamEncryptedAppTicket64.dll','Plugins/sdkencryptedappticket.dll','CIM2_Data/Plugins/sdkencryptedappticket.dll'}
            for prefix in ('CIM2_Data/Mono','CIM2_Data/Resources'):
                directory=self.game_root/prefix
                if directory.is_dir():
                    for path in directory.rglob('*'):
                        if path.is_file() or path.is_symlink():paths.add(path.relative_to(self.game_root).as_posix())
        rows=self._observe(sorted(paths))
        return hashlib.sha256(json.dumps(rows,sort_keys=True,separators=(',',':')).encode()).hexdigest()

    def _check_running(self):
        if self.running_check(self.game_root/'CIM2.exe'):raise NativeRuntimeError('请先关闭当前游戏，再切换运行架构。')

    def _store_snapshot(self,observed,directory):
        directory=_recovery_path(self.backup_root,directory)
        objects=_recovery_path(self.backup_root,self.recovery_root/'objects');objects.mkdir(parents=True,exist_ok=True)
        manifest=self.payload_root/'manifest.json'
        retained=_recovery_path(self.backup_root,self.recovery_root/'manifests'/(self.manifest_hash+'.json'))
        if manifest.is_file():
            if _sha(manifest)!=self.manifest_hash:raise NativeRuntimeError('运行时恢复清单校验失败。')
            if not retained.is_file():self._copy_verified(manifest,retained,self.manifest_hash,manifest.stat().st_size)
        elif not retained.is_file() or _sha(retained)!=self.manifest_hash:raise NativeRuntimeError('运行时恢复清单缺失或损坏。')
        for row in observed:
            if not row['exists']:continue
            source=_safe_path(self.game_root,row['path']);target=_recovery_path(self.backup_root,objects/row['sha256'])
            if not target.is_file():
                if 'data' in row:self._write_verified(row['data'],target,row['sha256'],row['size'])
                else:self._copy_verified(Path(row.get('source') or source),target,row['sha256'],row['size'])
            elif target.stat().st_size!=row['size'] or _sha(target)!=row['sha256']:raise NativeRuntimeError('已有运行时恢复文件损坏。',recovery_path=objects)
        staging=directory.with_name(directory.name+'.tmp-'+uuid.uuid4().hex);staging.mkdir(parents=True,exist_ok=False)
        record=dict(schema_version=1,game_root=str(self.game_root),manifest_sha256=self.manifest_hash,files=[{key:row[key] for key in ('path','exists','sha256','size')} for row in observed])
        try:
            (staging/'record.json').write_text(json.dumps(record,ensure_ascii=False,indent=2),encoding='utf-8')
            if directory.exists():raise NativeRuntimeError('运行时恢复记录已存在。')
            os.replace(staging,directory)
        finally:
            if staging.exists():shutil.rmtree(_recovery_path(self.backup_root,staging))
        return directory

    @staticmethod
    def _recipe_state(entries):
        return [dict(path=e['path'],exists=e['action']=='write',sha256=e.get('sha256') if e['action']=='write' else None,
                     size=e.get('size',0) if e['action']=='write' else 0) for e in entries]

    @staticmethod
    def _audio_transform(data,enabled):
        from native.audio_resampler import patch,unpatch
        try:return patch(data) if enabled else unpatch(data)
        except ValueError as error:raise NativeRuntimeError('运行时恢复文件校验失败。') from error

    def _audio_rows(self,rows,enabled):
        desired=[dict(row) for row in rows]
        executable=next(row for row in desired if row['path']=='CIM2.exe' and row['exists'])
        source=Path(executable.get('source') or _safe_path(self.game_root,'CIM2.exe'))
        original=executable.get('data')
        if original is None:original=source.read_bytes()
        transformed=self._audio_transform(original,enabled)
        executable.update(sha256=hashlib.sha256(transformed).hexdigest(),size=len(transformed),data=transformed)
        # Existing rows refer to the actual files; recovery rows already carry
        # verified object sources. Both enter the same atomic native transaction.
        for row in desired:
            if row['exists'] and 'source' not in row:row['source']=str(_safe_path(self.game_root,row['path']))
        return desired

    def _ensure_baseline32(self,observed):
        if (self.baseline_path/'record.json').is_file():
            if self._load_record(self.baseline_path)['enabled']:
                raise NativeRuntimeError('运行时恢复记录身份不匹配。')
            return
        if _architecture(self.game_root/'CIM2.exe')!=32:
            raise NativeRuntimeError('运行时恢复记录缺失或损坏。')
        canonical=self._audio_rows(observed,False)
        self._store_snapshot(canonical,self.baseline_path)

    def capture_state(self):
        enabled,manifest,observed=self._inspect_state()
        if manifest is None:return None
        self._check_running()
        if not enabled:
            self._ensure_baseline32(observed)
            baseline=self._load_record(self.baseline_path)
            if self._matches(observed,baseline['files']):return self.baseline_path
        directory=self.recovery_root/'snapshots'/uuid.uuid4().hex
        return self._store_snapshot(observed,directory)

    def _copy_verified(self,source,target,digest,size):
        target.parent.mkdir(parents=True,exist_ok=True);temporary=target.with_name(target.name+'.cim2mod-native-'+uuid.uuid4().hex+'.tmp')
        try:
            shutil.copyfile(source,temporary)
            if temporary.stat().st_size!=size or _sha(temporary)!=digest:raise NativeRuntimeError('运行时暂存文件校验失败。')
            os.replace(temporary,target)
        finally:temporary.unlink(missing_ok=True)

    def _write_verified(self,data,target,digest,size):
        target.parent.mkdir(parents=True,exist_ok=True)
        temporary=target.with_name(target.name+'.cim2mod-native-'+uuid.uuid4().hex+'.tmp')
        try:
            temporary.write_bytes(data)
            if temporary.stat().st_size!=size or _sha(temporary)!=digest:
                raise NativeRuntimeError('运行时暂存文件校验失败。')
            os.replace(temporary,target)
        finally:temporary.unlink(missing_ok=True)

    def _apply_file(self,row):
        target=_safe_path(self.game_root,row['path'])
        if row['exists']:
            if 'data' in row:self._write_verified(row['data'],target,row['sha256'],row['size'])
            else:self._copy_verified(Path(row['source']),target,row['sha256'],row['size'])
        else:target.unlink(missing_ok=True)

    def _restore_snapshot(self,directory):
        record=self._load_record(directory)
        for row in record['files']:self._apply_file(row)
        if not self._matches(self._observe([r['path'] for r in record['files']]),record['files']):raise NativeRuntimeError('运行时恢复复读失败。')

    def prepare(self,enabled,audio_enabled=False):
        if type(enabled) is not bool or type(audio_enabled) is not bool:
            raise ValueError('native runtime and audio modes must be boolean')
        current,manifest,observed=self._inspect_state()
        if not self._is_game():
            if enabled:raise NativeRuntimeError('64位运行需要选择游戏目录中的 Assembly-CSharp.dll。')
            return NativeRuntimePlan(self,False,False,[],observed)
        if not enabled and not audio_enabled and not current and not (self.baseline_path/'record.json').is_file():
            # A trusted repaired32 may be the first state seen by this app.
            original=self._audio_transform((self.game_root/'CIM2.exe').read_bytes(),False)
            if hashlib.sha256(original).hexdigest()==_sha(self.game_root/'CIM2.exe'):
                return NativeRuntimePlan(self,False,False,[],observed)
        manifest=self._manifest(required=True)
        if enabled:
            desired=self._desired64(manifest)
            for row in desired:
                if row['exists']:
                    source=Path(row['source'])
                    if not source.is_file() or source.stat().st_size!=row['size'] or _sha(source)!=row['sha256']:
                        raise NativeRuntimeError('64位运行文件缺失或校验失败：'+row['path'])
            if any(_architecture(Path(next(r['source'] for r in desired if r['path']==name)))!=64 for name in _AMD64_PATHS):
                raise NativeRuntimeError('64位原生运行文件架构不正确。')
        else:
            if (self.baseline_path/'record.json').is_file():
                baseline=self._load_record(self.baseline_path)
                if baseline['enabled']:raise NativeRuntimeError('运行时恢复记录身份不匹配。')
                desired=self._audio_rows(baseline['files'],audio_enabled)
            elif current:raise NativeRuntimeError('运行时恢复记录缺失或损坏。')
            else:desired=self._audio_rows(observed,audio_enabled)
        changed=not self._matches(observed,desired)
        if changed:self._check_running()
        return NativeRuntimePlan(self,enabled,changed,desired if changed else [],observed)

    def prepare_restore(self,snapshot):
        current,manifest,observed=self._inspect_state()
        if manifest is None:raise NativeRuntimeError('运行时恢复需要可信的原运行文件清单。')
        record=self._load_record(snapshot)
        if {e['path'] for e in record['files']}!={e['path'] for e in manifest}:raise NativeRuntimeError('运行时恢复文件集合不匹配。')
        changed=not self._matches(observed,record['files'])
        if changed:self._check_running()
        return NativeRuntimePlan(self,record['enabled'],changed,record['files'] if changed else [],observed)


class NativeRuntimePlan:
    def __init__(self,manager,expected_enabled,changed,desired,before):
        self.manager=manager;self.expected_enabled=expected_enabled;self.changed=changed;self._desired=desired;self._before=before
        self.files=tuple(dict(path=r['path'],action='write' if r['exists'] else 'remove',sha256=r['sha256'],size=r['size']) for r in desired)
        self.backup_ref=str(manager.baseline_path) if manager.game_root is not None else None
        self.previous_state=None;self._used=False

    @contextmanager
    def commit_context(self, *, after_verified=None):
        if self._used:raise NativeRuntimeError('运行时事务不能重复执行。')
        self._used=True
        if not self.changed:
            yield self
            return
        manager=self.manager;manager._check_running()
        paths=[r['path'] for r in self._desired]
        observed=manager._observe(paths)
        if not manager._matches(observed,self._before):raise NativeRuntimeError('游戏运行文件在准备后发生变化，请重新读取。')
        if not manager.inspect() and not (manager.baseline_path/'record.json').exists():
            manager._ensure_baseline32(observed)
        self.previous_state=manager._store_snapshot(observed,manager.recovery_root/'transactions'/uuid.uuid4().hex)
        applied=False
        try:
            for row in self._desired:
                applied=True;manager._apply_file(row)
            if not manager._matches(manager._observe(paths),self._desired):raise NativeRuntimeError('运行时文件写入复读失败。')
            yield self
            if not manager._matches(manager._observe(paths),self._desired) or manager.inspect()!=self.expected_enabled:raise NativeRuntimeError('运行时事务完成校验失败。')
            if after_verified is not None: after_verified()
        except BaseException as error:
            try:
                if applied:
                    manager._restore_snapshot(self.previous_state)
                    if not manager._matches(manager._observe(paths),self._before):raise NativeRuntimeError('运行时恢复后仍与事务原文件不一致。')
            except BaseException as rollback:
                raise NativeRuntimeError('运行时切换失败，恢复未完成；请保留恢复记录。',file_state='unknown',recovery_path=self.previous_state) from rollback
            state='unknown' if getattr(error,'file_state',None)=='unknown' else 'rolled_back' if applied else 'unchanged'
            raise NativeRuntimeError('运行时切换未完成，原运行文件已恢复：'+str(error),file_state=state,recovery_path=self.previous_state) from error
