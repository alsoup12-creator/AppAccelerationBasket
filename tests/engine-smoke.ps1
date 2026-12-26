$ErrorActionPreference='Stop'
$assembly=[Reflection.Assembly]::LoadFrom((Resolve-Path "$PSScriptRoot\..\dist\应用加速箩筐.exe").Path)
$type=$assembly.GetType('LiveEngine',$true)
if(!$type.GetMethod('VeeeReady',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,$null)){throw 'Veee preflight failed'}
$engine=[Activator]::CreateInstance($type,$true)
try{
    $type.GetMethod('Start',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($engine,@('C:\Program Files\Google\Chrome\Application\chrome.exe',15236,15235))
    foreach($lane in 'socks','http'){
        $type.GetMethod('Select',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($engine,@($lane))
        if($type.GetMethod('Read',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($engine,$null) -ne $lane){throw 'readback failed'}
        "PASS production selector $lane"
    }
}finally{$engine.Dispose()}
