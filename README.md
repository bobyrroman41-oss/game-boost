# GameBoost

Файл с GitHub сам не распаковывается. Браузер кладёт архив в папку «Загрузки»:

`C:\Users\Имя\Downloads\game-boost-master.zip`

Дальше человеку нужно сделать так:

1. Открыть «Загрузки», щёлкнуть архив правой кнопкой и выбрать «Извлечь все».
2. Windows создаст папку `C:\Users\Имя\Downloads\game-boost-master`.
3. Открыть эту папку, щёлкнуть по адресной строке, написать `powershell` и нажать Enter.
4. В появившемся окне выполнить:

```powershell
dotnet run -c Release
```

Перед этим на компьютере должен стоять [.NET 8 SDK](https://dotnet.microsoft.com/ru-ru/download/dotnet/8.0). Без него команда `dotnet` не запустится: на GitHub лежит исходный код, а не готовый `GameBoost.exe`.
