# Precisa do VB-Audio Virtual Cable e do Virtual Audio Cable Lite.
cd "$(dirname "$0")/.."
/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe -nologo -codepage:65001 -unsafe -platform:x64 -optimize '-out:tests\cabotest.exe' 'src\Wasapi.cs' 'src\Dsp.cs' 'src\Engine.cs' 'tests\CaboTest.cs' && ./tests/cabotest.exe "$@"
