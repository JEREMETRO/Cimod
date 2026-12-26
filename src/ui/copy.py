"""Player-facing text. Additions and rewrites require the user's wording review."""
APP_TITLE = 'Cimod'
APP_SUBTITLE = 'Cities in Motion 2 参数与修复工具'
PAGES = {'preferences': '出行偏好', 'transit': '公交出行', 'daily': '日常活动', 'repairs': '游戏修复'}
DAILY_GROUPS = ('时间安排', '活动生成', '活动组合')
SELECT_FILE = '选择文件…'
CHANGE_FILE = '更换…'
SAVE_ALL = '保存全部更改'
SAVE_OPTIONS = '保存选项'
RESTORE_BACKUP = '恢复备份…'
SAVE_ITEM = '保存此项'
NO_FILE = '请选择游戏文件'
CLEAN = '已读取 · 无未保存更改'
READING = '正在读取游戏文件…'
SAVING = '正在保存…'
SAVED = '已保存。请重启游戏以加载更改。'
RESTORED = '已恢复备份并重新读取设置。'
CANCELLED = '已取消，未写入文件。'
INVALID = '请检查标出的设置。'
EDIT_DAILY = '编辑日常活动'
SAVE_WARNING = '保存前请退出游戏。将修改以下文件并创建备份。'
RESTORE_WARNING = '将用以下备份替换整个所选游戏文件及对应设置。'
UNKNOWN_FIX = '无法确认此修复状态'
NO_SYNC_DIAGNOSTICS = '尚未生成诊断日志。'
NO_BACKUP = '此文件没有可恢复的备份。'
STAGE_FIX = {'title': '算路算法优化', 'confirm': SAVE_ITEM,
             'upgrade': '现有补丁待升级。保持勾选并保存即可启用算路算法优化。'}
HIDPI_FIX = {'title': '高分屏适配'}
POV_DESCRIPTION = '开启后，可点击车辆或市民详情页的摄像机按钮进入第一人称视角。'
BUS_TIMETABLE_FIX = {'description': '设置各交通方式线路的服务时段、班距、车型或编组。双车库线路分别设置上下行。',
                     'confirm': '保存线路排班设置'}
FIXES = {
    'ui_mesh_capacity': {
        'title': '界面绘制修复', 'toggle': '启用界面绘制修复',
        'description': '修正界面绘制缓冲区长度不一致的问题。',
        'confirm': '保存界面绘制修复', 'saved': '界面绘制修复已保存。',
    },
    'map_recovery': {
        'title': '地图缓存与加载保护', 'toggle': '启用地图修复',
        'description': '缓存创意工坊地图，载入前检查地图文件。',
        'confirm': '保存地图修复', 'saved': '地图修复已保存。',
    },
    'multiplayer_sync': {
        'title': '多人线路同步修复',
        'description': '同步线路和车站操作，检测到失步时暂停游戏。联机双方需使用相同的 DLL 并开启此项。',
        'confirm': '保存多人同步修复',
    },
    'object_display': {
        'title': '对象显示修复',
        'description': '分批绘制线路、车辆和站点标记，修复大量对象同时显示时的缺失问题。',
    },
}


def dirty_status(active: int, held: int = 0) -> str:
    text = f'{active}项未保存' if active else CLEAN
    return text + (f' · {held}项草稿暂不保存' if held else '')
