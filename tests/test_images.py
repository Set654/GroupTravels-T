from io import BytesIO
import unittest

from PIL import Image

from ocr_app.errors import OcrError
from ocr_app.image_worker import prepare_image
from ocr_app.images import ImageProcessor
from ocr_app.settings import MAX_FILE_BYTES
from tests.test_api import image_bytes


class ImageValidationTests(unittest.TestCase):
    def assert_code(self, code, data, mime):
        with self.assertRaises(OcrError) as caught:
            prepare_image(data, mime)
        self.assertEqual(caught.exception.code, code)

    def test_jpeg_and_png_are_decoded_and_metadata_removed(self):
        for format, mime in [('JPEG','image/jpeg'), ('PNG','image/png')]:
            with self.subTest(format=format):
                result = prepare_image(image_bytes(format), mime)
                with Image.open(BytesIO(result)) as image:
                    self.assertEqual(image.format, 'JPEG')
                    self.assertEqual(image.mode, 'RGB')
                    self.assertEqual(image.getexif(), {})

    def test_mime_and_magic_mismatch(self):
        self.assert_code('INVALID_RECEIPT_FILE', image_bytes('PNG'), 'image/jpeg')
        self.assert_code('UNSUPPORTED_RECEIPT_TYPE', image_bytes('GIF'), 'image/png')
        self.assert_code('UNSUPPORTED_RECEIPT_TYPE', image_bytes('PNG'), 'application/pdf')

    def test_octet_stream_checks_actual_image_type(self):
        result = prepare_image(image_bytes('JPEG'), 'application/octet-stream')
        self.assertTrue(result.startswith(b'\xff\xd8'))
        self.assert_code('UNSUPPORTED_RECEIPT_TYPE', image_bytes('GIF'), 'application/octet-stream')

    def test_empty_corrupt_and_truncated_files(self):
        for data in [b'', b'not image', image_bytes('PNG')[:30], image_bytes('JPEG')[:-50]]:
            with self.subTest(length=len(data)):
                self.assert_code('INVALID_RECEIPT_FILE', data, 'image/png' if data.startswith(b'\x89PNG') else 'image/jpeg')

    def test_pixel_limit_is_inclusive(self):
        result = prepare_image(image_bytes('PNG', (5000,4000)), 'image/png')
        with Image.open(BytesIO(result)) as image:
            self.assertLessEqual(max(image.size), 2048)
        self.assert_code('RECEIPT_TOO_LARGE', image_bytes('PNG', (5001,4000)), 'image/png')

    def test_side_limit_is_inclusive(self):
        self.assertTrue(prepare_image(image_bytes('PNG', (10000,1)), 'image/png'))
        self.assert_code('RECEIPT_TOO_LARGE', image_bytes('PNG', (10001,1)), 'image/png')

    def test_decodable_file_at_exact_byte_limit(self):
        data = image_bytes('JPEG')
        data += b'\x00' * (MAX_FILE_BYTES - len(data))
        self.assertTrue(prepare_image(data, 'image/jpeg'))
        self.assert_code('RECEIPT_TOO_LARGE', data+b'\x00', 'image/jpeg')

    def test_transparency_is_composited_on_white(self):
        stream = BytesIO()
        Image.new('RGBA', (10,10), (0,0,0,0)).save(stream, format='PNG')
        result = prepare_image(stream.getvalue(), 'image/png')
        with Image.open(BytesIO(result)) as image:
            self.assertTrue(all(c > 245 for c in image.getpixel((0,0))))

    def test_animated_png_is_rejected(self):
        stream = BytesIO()
        first = Image.new('RGB',(10,10),'white')
        first.save(stream, format='PNG', save_all=True, append_images=[Image.new('RGB',(10,10),'black')], duration=100, loop=0)
        self.assert_code('INVALID_RECEIPT_FILE', stream.getvalue(), 'image/png')


class ImageProcessTests(unittest.IsolatedAsyncioTestCase):
    async def test_real_worker_success_and_error(self):
        processor = ImageProcessor()
        self.assertTrue((await processor.prepare(image_bytes('PNG'), 'image/png')).startswith(b'\xff\xd8'))
        with self.assertRaises(OcrError) as caught:
            await processor.prepare(b'not image', 'image/jpeg')
        self.assertEqual(caught.exception.code, 'INVALID_RECEIPT_FILE')
