# uso: motor.sh [pasta] [comeco do nome da saida] [comeco do nome da entrada]. Sem a saida, toca no cabo virtual e atrapalha quem estiver usando ele.
cd "$(dirname "$0")/.."; T="$(cygpath -w "${TMPDIR:-/tmp}")"; T="${1:-$T}"
/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe -nologo -codepage:65001 -unsafe -platform:x64 -optimize '-out:tests\motortest.exe' 'src\Wasapi.cs' 'src\Dsp.cs' 'src\Engine.cs' 'src\Timeline.cs' 'tests\MotorTest.cs' && ./tests/motortest.exe "$T" "${2:-CABLE Input}" "${3:-Viol}"
