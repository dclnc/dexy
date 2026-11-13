# Helpers shared by the tests.
Add-Type -Namespace DexyTest -Name Power -MemberDefinition @'
[DllImport("powrprof.dll")]
static extern uint CallNtPowerInformation(int level, System.IntPtr inBuf, uint inLen, out uint outBuf, uint outLen);
// SystemExecutionState (16): aggregate ES_* flags currently requested on this machine.
public static uint State() { uint v; CallNtPowerInformation(16, System.IntPtr.Zero, 0, out v, 4); return v; }
'@

$ES_SYSTEM_REQUIRED = 0x1
$ES_DISPLAY_REQUIRED = 0x2

# Count of processes holding display / system requests is not exposed without admin, so
# tests compare the aggregate flags before and after Dexy toggles.
function Get-AwakeFlags { [DexyTest.Power]::State() -band 0x3 }
