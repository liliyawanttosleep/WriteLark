"""One model program for several trial copies; runs until it is stopped: shared_model.py [port]
Start the copies with WRITELARK_TRIAL_MODEL=http://127.0.0.1:<port>."""
import os, subprocess, sys
D = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'data', 'downloads'); port = sys.argv[1] if len(sys.argv) > 1 else '18480'
sys.exit(subprocess.call([os.path.join(D, 'x-llama', 'llama-server.exe'), '-m', os.path.join(D, 'model', 'Qwen3-4B-Q4_K_M.gguf'), '--host', '127.0.0.1', '--port', port, '-ngl', '99', '-c', '16384', '-np', '3', '--jinja', '--no-webui', '--cache-ram', '0', '--load-mode', 'none', '--api-key', 'trial'], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, creationflags=0x08000000))
