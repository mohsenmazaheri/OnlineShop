# Image search model

Image search (`.env` `IMAGE_SEARCH=true`) runs an open vision model on the shop's own
server: the image encoder of OpenAI's CLIP ViT-B/32, converted to ONNX and compressed to 8-bit numbers (MIT licence).
The shop never downloads it by itself (no outside service while it runs): put the file in this folder once.

```bash
cd deploy/models
curl -L --fail -o vision_model_quantized.onnx \
  https://huggingface.co/Xenova/clip-vit-base-patch32/resolve/main/onnx/vision_model_quantized.onnx
sha256sum vision_model_quantized.onnx
# 583fd1110a514667812fee7d684952aaf82a99b959760c8d7dca7e0ab9839299  vision_model_quantized.onnx
```

- Size about 89 MB; the API needs about 300–500 MB more memory once the first photo is searched.
- Another folder: `IMAGE_SEARCH_MODELS=/path/to/folder` in `.env` (the file name stays `vision_model_quantized.onnx`).
- Restart the API after adding or replacing the file (`docker compose up -d api`). The product images' vectors are made
  in the background, a few hundred a minute; a new model file makes them all again.
- `*.onnx` files here are ignored by Git.
