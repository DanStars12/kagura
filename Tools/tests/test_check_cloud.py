import importlib.util
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('check_cloud', Path(__file__).resolve().parents[1] / 'check_cloud.py')
check = importlib.util.module_from_spec(spec)
spec.loader.exec_module(check)


class ValidationTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.paths = set()
        for name in check.REQUIRED:
            self.write(name, '')
        self.write('ProjectSettings/ProjectVersion.txt', 'm_EditorVersion: 6000.7.0f1\n')
        self.write('ProjectSettings/ProjectSettings.asset', '  cloudProjectId: \n  organizationId: \n  next: 1\n')
        self.write('ProjectSettings/UnityConnectSettings.asset', 'UnityConnectSettings:\n  m_Enabled: 0\n')
        self.write('Packages/manifest.json', '{"dependencies":{"com.unity.render-pipelines.universal":"17.7.0","com.unity.pipeline":"1.1.0"}}')
        self.write('Packages/packages-lock.json', '{"dependencies":{"com.unity.render-pipelines.universal":{"version":"17.7.0"},"com.unity.pipeline":{"version":"1.1.0"}}}')

    def write(self, name, text):
        f = self.root / name
        f.parent.mkdir(parents=True, exist_ok=True)
        f.write_text(text, encoding='utf-8')
        self.paths.add(name)

    def issues(self):
        return check.validate(self.root, self.paths)[0]

    def test_empty_cloud_and_valid_configuration(self):
        self.assertEqual([], self.issues())

    def test_cloud_identifier_rejected(self):
        self.write('ProjectSettings/ProjectSettings.asset', '  cloudProjectId: unexpected\n  organizationId: \n')
        self.assertIn('Unity Cloud field not verified empty: cloudProjectId', self.issues())

    def test_missing_meta_rejected(self):
        self.write('Assets/Sword.cs', '// test\n')
        self.assertIn('missing tracked asset metadata: Assets/Sword.cs.meta', self.issues())

    def test_duplicate_guid_rejected(self):
        for name in ('A', 'B'):
            self.write(f'Assets/{name}.cs', '')
            self.write(f'Assets/{name}.cs.meta', 'guid: ' + 'a' * 32 + '\n')
        self.assertTrue(any('duplicate metadata GUID' in x for x in self.issues()))

    def test_ignored_directory_rejected_if_tracked(self):
        self.write('Assets/PipelineTest/model.fbx', '')
        self.assertTrue(any('forbidden tracked path' in x for x in self.issues()))

    def test_invalid_manifest_rejected(self):
        self.write('Packages/manifest.json', 'not json')
        self.assertTrue(any('manifest or package lock' in x for x in self.issues()))

    def test_credential_detected_without_echoing_value(self):
        fake = 'ghp_' + 'x' * 36
        self.write('test.txt', fake)
        issues = self.issues()
        self.assertIn('possible credential pattern: test.txt', issues)
        self.assertTrue(all(fake not in x for x in issues))

    def test_lfs_pointer_counted(self):
        self.write('large.blend', 'version https://git-lfs.github.com/spec/v1\noid sha256:' + 'a' * 64 + '\nsize 1000\n')
        issues, pointers = check.validate(self.root, self.paths)
        self.assertEqual([], issues)
        self.assertEqual(1, pointers)


if __name__ == '__main__':
    unittest.main()
