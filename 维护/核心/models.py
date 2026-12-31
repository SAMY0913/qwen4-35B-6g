import sys
from pathlib import Path
ROOT=Path(sys.executable).resolve().parents[1] if getattr(sys,'frozen',False) else Path(__file__).resolve().parents[2]
FILES={'IQ2': [['Qwen4-35B-A3B-AD-IQ2_XS-PLE-00001-of-00002.gguf', 12578576672, 'ade2830dc4b78268a951a99de04b8d2270b793b8beb1b094741235c229aef0ec'], ['Qwen4-35B-A3B-AD-IQ2_XS-PLE-00002-of-00002.gguf', 11520258240, '2d9a403278920808f7461259e37b0ab01e0616228eb4e946e79e3d9c8aa6aac0']], 'Q4': [['Qwen4-35B-A3B-AD-Q4-Quality-00001-of-00002.gguf', 24349303072, '73863e18ccb12fa05915ef687d5b6fc8281de34598cd8a4a35a159d16ed7c2de'], ['Qwen4-35B-A3B-AD-Q4-Quality-00002-of-00002.gguf', 11520258240, 'ee5d5cdd978c4b8ec96a699130932d71889f4ea5bb4db2b0e31b596d4c986838']]}
MODELS={key:[[str(ROOT/'models'/key/name),size,h] for name,size,h in parts] for key,parts in FILES.items()}
