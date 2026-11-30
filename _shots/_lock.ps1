$fs = [System.IO.File]::Open('D:\MyApp\AFM-EST文件管理器\AFM-EST-data\demo\locked.txt',[System.IO.FileMode]::Open,[System.IO.FileAccess]::ReadWrite,[System.IO.FileShare]::None)
Start-Sleep -Seconds 20
$fs.Close()
