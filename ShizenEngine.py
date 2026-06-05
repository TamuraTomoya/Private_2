import asyncio
import struct
import sys
from bleak import BleakScanner, BleakClient
import os
import datetime
import pytz
import git  # GitPythonライブラリ

# Git関連の設定
GIT_REPO_PATH   = "C:/Users/tomoy/Desktop/GitTest/"  # ローカルのGitリポジトリ
GIT_REMOTE_NAME = "origin"
GIT_BRANCH_NAME = "master"
COMMIT_MESSAGE  = "Update smooth_interpolated_sensor_values"

# キャラクタリスティック UUID の設定
WIND_DATA_UUID    = "00002a72-0000-1000-8000-00805f9b34fb"  # 風速
WINDDIR_DATA_UUID = "00002a73-0000-1000-8000-00805f9b34fb"  # 風向
VTEMP_DATA_UUID   = "00002a6e-0000-1000-8000-00805f9b34fb"  # 仮温度

# グローバル変数：最新の値（BLEから取得）
current_wind_speed = None  # 例: "0.20 m/s"
current_wind_dir   = None  # 例: 86（整数値、0～360）
current_vtemp      = None  # 例: "25.30℃"

# グローバルなリスト（各値の文字列表現を蓄積）
wind_speed_list = []
wind_dir_list   = []
vtemp_list      = []

async def notification_handler(sender, data):
    """
    BLE通知受信時のコールバック関数  
    ・WIND_DATA_UUID：風速は4バイトのfloatとして解釈（※必要なら変換方法を調整）
    ・WINDDIR_DATA_UUID：風向は生データが2バイトの場合、整数値として扱う  
    ・VTEMP_DATA_UUID：仮温度は4バイトのfloatとして解釈
    """
    global current_wind_speed, current_wind_dir, current_vtemp
    try:
        sender_str = str(sender).lower()
        if WIND_DATA_UUID.lower() in sender_str:
            current_wind_speed = struct.unpack('<f', data)[0]
        elif WINDDIR_DATA_UUID.lower() in sender_str:
            if len(data) == 4:
                raw_val = int.from_bytes(data[0:2], byteorder='little')
                current_wind_dir = raw_val / 1.0
            else:
                current_wind_dir = None
        elif VTEMP_DATA_UUID.lower() in sender_str:
            current_vtemp = struct.unpack('<f', data)[0]
        else:
            pass
    except Exception as e:
        sys.stdout.write("\r[BLE] データ変換エラー: " + str(e))
        sys.stdout.flush()

async def display_loop():
    """
    定期的に最新の値を1行にまとめて表示し、同時に各値をグローバルリストに蓄積するループ  
    なお、各リストのサイズが300に達したら、データをGitHubへPushするタスクを並行実行
    """
    global wind_speed_list, wind_dir_list, vtemp_list
    while True:
        wind_speed_str = f"{current_wind_speed:.2f}" if current_wind_speed is not None else "-- m/s"
        wind_dir_str   = f"{int(current_wind_dir)}"    if current_wind_dir is not None else "--°"
        vtemp_str      = f"{current_vtemp:.2f}"         if current_vtemp is not None else "--"
        
        out_str = (f"風速: {wind_speed_str}m/s | "
                   f"風向: {wind_dir_str}° | "
                   f"仮温度: {vtemp_str}℃")
        sys.stdout.write("\r" + out_str)
        sys.stdout.flush()
        
        # 蓄積用リストに現在の値を追加
        wind_speed_list.append(wind_speed_str)
        wind_dir_list.append(wind_dir_str)
        vtemp_list.append(vtemp_str)
        
        # 各リストの要素数が600に達したらGitHubへPushする
        if len(wind_speed_list) >= 600:
            # コピーしてからリストをクリア（同時に新たなデータを受け付ける）
            ws_data = wind_speed_list.copy()
            wd_data = wind_dir_list.copy()
            vt_data = vtemp_list.copy()
            wind_speed_list.clear()
            wind_dir_list.clear()
            vtemp_list.clear()
            # 並行してGitHub Push処理を実行
            asyncio.create_task(push_data_to_github(ws_data, wd_data, vt_data))
        
        await asyncio.sleep(0.1)

def save_and_commit_data(wind_data, wind_dir_data, vtemp_data):
    """
    同期関数  
    ・各センサのデータをファイルに保存  
    ・Gitリポジトリにステージング、コミット、Pushする
    ファイル名はJSTの分の下一桁をサフィックスとして設定
    """
    now = datetime.datetime.now(pytz.timezone('Asia/Tokyo'))
    file_suffix = now.minute % 10
    GIT_FILE_PATH_Wind    = os.path.join(GIT_REPO_PATH, f"smooth_interpolated_wind_values_{file_suffix}.txt")
    GIT_FILE_PATH_WindDir = os.path.join(GIT_REPO_PATH, f"smooth_interpolated_wind_dir_values_{file_suffix}.txt")
    GIT_FILE_PATH_VTemp   = os.path.join(GIT_REPO_PATH, f"smooth_interpolated_vtemp_values_{file_suffix}.txt")
    
    with open(GIT_FILE_PATH_Wind, 'w') as f:
        for value in wind_data:
            f.write(f"{value}\n")
    with open(GIT_FILE_PATH_WindDir, 'w') as f:
        for value in wind_dir_data:
            f.write(f"{value}\n")
    with open(GIT_FILE_PATH_VTemp, 'w') as f:
        for value in vtemp_data:
            f.write(f"{value}\n")
    print(f"\nファイルを保存しました: {GIT_FILE_PATH_Wind}, {GIT_FILE_PATH_WindDir}, {GIT_FILE_PATH_VTemp}")
    
    try:
        repo = git.Repo(GIT_REPO_PATH)
        if repo.bare:
            raise Exception("指定されたディレクトリはGitリポジトリではありません。")
        repo.git.add(GIT_FILE_PATH_Wind)
        repo.git.add(GIT_FILE_PATH_WindDir)
        repo.git.add(GIT_FILE_PATH_VTemp)
        repo.index.commit(COMMIT_MESSAGE)
        print("変更をリモートリポジトリにプッシュ中...")
        repo.git.push(GIT_REMOTE_NAME, GIT_BRANCH_NAME)
        print("ファイルをGitHubにプッシュしました。")
    except git.exc.GitCommandError as e:
        print(f"Gitコマンドでエラーが発生しました: {e}")
    except Exception as e:
        print(f"予期しないエラーが発生しました: {e}")

async def push_data_to_github(wind_data, wind_dir_data, vtemp_data):
    """
    非同期関数  
    同期処理であるsave_and_commit_data()を、別スレッドで実行する
    """
    await asyncio.to_thread(save_and_commit_data, wind_data, wind_dir_data, vtemp_data)

async def main():
    print("BLE デバイスをスキャン中...")
    devices = await BleakScanner.discover()
    target_device = None
    for d in devices:
        if d.name and "ULSA M5B" in d.name:
            target_device = d
            break
    if target_device is None:
        print("ULSA M5B デバイスが見つかりませんでした。")
        return
    print(f"\n対象デバイスを発見: {target_device.name}, アドレス: {target_device.address}")
    
    async with BleakClient(target_device.address) as client:
        if client.is_connected:
            print("デバイスに接続しました。")
        else:
            print("接続に失敗しました。")
            return
        
        # デバッグ用：検出されたGATTサービスを表示
        services = await client.get_services()
        print("検出された GATT サービス:")
        for service in services:
            print(f"  {service}")
        
        print("値取得を開始します...")
        await client.start_notify(WIND_DATA_UUID, notification_handler)
        await client.start_notify(WINDDIR_DATA_UUID, notification_handler)
        await client.start_notify(VTEMP_DATA_UUID, notification_handler)
        
        # 表示用タスクをバックグラウンドで開始
        display_task = asyncio.create_task(display_loop())
        
        # 例として30秒間データ取得
        await asyncio.sleep(86400)
        
        display_task.cancel()
        print("\n値取得を停止します...")
        await client.stop_notify(WIND_DATA_UUID)
        await client.stop_notify(WINDDIR_DATA_UUID)
        await client.stop_notify(VTEMP_DATA_UUID)

if __name__ == "__main__":
    asyncio.run(main())
