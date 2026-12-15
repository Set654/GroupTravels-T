"""Изолированное декодирование: при таймауте этот процесс можно завершить."""
from io import BytesIO
import json
import sys
import warnings

from PIL import Image, ImageOps, UnidentifiedImageError

from .errors import OcrError
from .settings import MAX_FILE_BYTES, MAX_PIXELS, MAX_SIDE


def prepare_image(raw, declared_type):
    if not raw:
        raise OcrError('INVALID_RECEIPT_FILE')
    if len(raw) > MAX_FILE_BYTES:
        raise OcrError('RECEIPT_TOO_LARGE')
    if declared_type not in {'image/jpeg', 'image/png', 'application/octet-stream'}:
        raise OcrError('UNSUPPORTED_RECEIPT_TYPE')
    Image.MAX_IMAGE_PIXELS = MAX_PIXELS
    try:
        with warnings.catch_warnings():
            warnings.simplefilter('error', Image.DecompressionBombWarning)
            with Image.open(BytesIO(raw)) as image:
                if image.format not in {'JPEG', 'PNG'}:
                    raise OcrError('UNSUPPORTED_RECEIPT_TYPE')
                media = 'image/jpeg' if image.format == 'JPEG' else 'image/png'
                if declared_type not in {media, 'application/octet-stream'}:
                    raise OcrError('INVALID_RECEIPT_FILE')
                width, height = image.size
                if width > MAX_SIDE or height > MAX_SIDE or width * height > MAX_PIXELS:
                    raise OcrError('RECEIPT_TOO_LARGE')
                if getattr(image, 'n_frames', 1) != 1:
                    raise OcrError('INVALID_RECEIPT_FILE')
                image.verify()
            with Image.open(BytesIO(raw)) as image:
                image.load()
                oriented = ImageOps.exif_transpose(image)
                oriented.thumbnail((2048, 2048), Image.Resampling.LANCZOS)
                rgba = oriented.convert('RGBA')
                background = Image.new('RGBA', rgba.size, 'white')
                rgb = Image.alpha_composite(background, rgba).convert('RGB')
                output = BytesIO()
                rgb.save(output, format='JPEG', quality=95)
                return output.getvalue()
    except (Image.DecompressionBombError, Image.DecompressionBombWarning):
        raise OcrError('RECEIPT_TOO_LARGE') from None
    except (UnidentifiedImageError, OSError, ValueError, SyntaxError, EOFError):
        raise OcrError('INVALID_RECEIPT_FILE') from None


def main():
    try:
        prepared = prepare_image(sys.stdin.buffer.read(MAX_FILE_BYTES + 1), sys.argv[1])
        sys.stdout.buffer.write(b'{"ok":true}\n' + prepared)
    except OcrError as exc:
        sys.stdout.buffer.write(json.dumps({'error': exc.code}).encode('ascii') + b'\n')
    except Exception:
        # No image bytes, filesystem paths, or exception messages in stdout/stderr.
        sys.stdout.buffer.write(b'{"error":"INVALID_RECEIPT_FILE"}\n')


if __name__ == '__main__':
    main()
