import subprocess, os

VSB = r"C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\amd64"
exe = os.path.join(VSB, "MSBuild" + ".exe")
proj = r"C:\Users\Administrator\WorkBuddy\2026-12-18-21-39-15\OCAT.WinUI\src\OCAT.WinUI\OCAT.WinUI.csproj"
outdir = r"C:\Users\Administrator\WorkBuddy\2026-12-18-21-39-15\OCAT.WinUI\release\single-file"
log = r"C:\Users\Administrator\WorkBuddy\2026-12-18-21-39-15\ocat_publish.log"

common = ["/p:Configuration=Release", "/p:Platform=x64",
          "/p:RuntimeIdentifier=win-x64", "/v:minimal", "/nologo"]

def run(args, tag):
    print("=== " + tag + " ===")
    p = subprocess.run([exe, proj] + args, stdout=subprocess.PIPE,
                       stderr=subprocess.STDOUT, text=True)
    with open(log, "a", encoding="utf-8") as f:
        f.write("\n\n### " + tag + " EXIT:" + str(p.returncode) + "\n" + (p.stdout or ""))
    print("EXIT:", p.returncode)
    print((p.stdout or "")[-5000:])
    return p.returncode

if os.path.exists(log):
    os.remove(log)

# 1) 带 RID 还原
run(["/t:Restore"] + common, "RESTORE win-x64")

# 2) 自包含单文件发布
run(["/t:Publish"] + common + [
    "/p:PublishSingleFile=true",
    "/p:SelfContained=true",
    "/p:WindowsAppSDKSelfContained=true",
    "/p:PublishTrimmed=false",
    "/p:PublishDir=" + outdir + "\\",
], "PUBLISH single-file self-contained")

print("=== OUTDIR ===")
if os.path.isdir(outdir):
    for f in os.listdir(outdir):
        fp = os.path.join(outdir, f)
        print("  ", f, (str(os.path.getsize(fp)) + " bytes") if os.path.isfile(fp) else "<dir>")
