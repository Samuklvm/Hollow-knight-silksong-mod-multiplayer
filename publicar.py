"""Prepara o pacote estável antes de assinar o commit de publicação."""
import hashlib
from pathlib import Path
import re
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

root = Path(__file__).resolve().parent
sources = root / "Preparar"
channel = root / "canal"
channel.mkdir(exist_ok=True)
package = channel / "campanha.zip"
version = re.search(r'AssemblyVersion\("(\d+\.\d+\.\d+\.\d+)"\)', (sources / "Dupla.cs").read_text(encoding="utf-8")).group(1)
with ZipFile(package.with_suffix(".tmp"), "w") as out:
    for name in ["Dupla.cs", "DuoMenu.cs", "DuoRelay.cs", "DuoSlots.cs", "DuoMap.cs", "DuoFlags.txt"]:
        out.writestr(ZipInfo(name), (sources / name).read_bytes(), compress_type=ZIP_DEFLATED)
package.with_suffix(".tmp").replace(package)
digest = hashlib.sha256(package.read_bytes()).hexdigest()
(channel / "estavel.txt").write_bytes(f"{version} {digest}\n".encode("ascii"))
print(f"Canal preparado para a versão {version}.")
