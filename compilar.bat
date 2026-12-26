@echo off
cd /d "%~dp0"
set "SAIDA=%~1"
if "%SAIDA%"=="" set "SAIDA=Violao Limpo.exe"
set F=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%F%\csc.exe" -nologo -nowarn:618 -codepage:65001 -unsafe -optimize -platform:x64 -target:winexe -win32icon:src\icone.ico -win32manifest:src\app.manifest -resource:src\Janela.xaml,Janela.xaml -resource:src\Cartao.xaml,Cartao.xaml -resource:src\Estilos.xaml,Estilos.xaml -lib:"%F%\WPF" -r:PresentationFramework.dll -r:PresentationCore.dll -r:WindowsBase.dll -r:System.Xaml.dll "-out:%SAIDA%" src\Wasapi.cs src\Dsp.cs src\Engine.cs src\Timeline.cs src\Controles.cs src\Afinador.cs src\App.cs
