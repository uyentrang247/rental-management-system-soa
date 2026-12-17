import importlib.util
import math
from pathlib import Path
from contextlib import closing
import unittest
import sqlite3
import tempfile
from types import SimpleNamespace
from unittest.mock import patch

spec = importlib.util.spec_from_file_location('repair', Path(__file__).with_name('repair.py'))
repair = importlib.util.module_from_spec(spec)
spec.loader.exec_module(repair)

class MaintenanceTests(unittest.TestCase):
    def test_binding_uses_real_branch_owner_not_old_id(self):
        rows = [{'Id': 19, 'LandlordId': 42, 'Address': '170 An D\u01b0\u01a1ng V\u01b0\u01a1ng, Quy Nh\u01a1n'}]
        self.assertEqual((42, 19), repair.resolve_binding(rows, '170 an duong vuong'))

    def test_missing_branch_is_not_guessed(self):
        self.assertIsNone(repair.resolve_binding([], '88 han mac tu'))

    def test_ambiguous_branch_fails_closed(self):
        rows = [{'Id': i, 'LandlordId': i, 'Address': '170 An Duong Vuong'} for i in [1, 2]]
        with self.assertRaises(ValueError): repair.resolve_binding(rows, '170 an duong vuong')

    def test_invalid_embeddings_never_replace_good_vectors(self):
        for vectors in [[], [[0, 0]], [[math.nan, 1]], [[1, 0], [1, 0, 0]]]:
            with self.assertRaises(ValueError): repair.validate_vectors(vectors, 2)
        self.assertEqual([[0.6, 0.8]], repair.validate_vectors([[3, 4]], 1))

class DatabaseMaintenanceTests(unittest.TestCase):
    def fixture(self, root):
        for service in ('rag', 'room'): (root / (service+'-service')).mkdir()
        with closing(sqlite3.connect(root/'room-service/room.db')) as db:
            db.execute('CREATE TABLE Branches(Id INTEGER,LandlordId INTEGER,Address TEXT,IsDeleted INTEGER)')
            db.execute("INSERT INTO Branches VALUES(19,42,'170 An Duong Vuong',0)")
            db.commit()
        with closing(sqlite3.connect(root/'rag-service/rag.db')) as db:
            db.execute('CREATE TABLE KnowledgeDocuments(Id INTEGER,LandlordId INTEGER,BranchId INTEGER,FileName TEXT,Status TEXT,AccessScope TEXT,CreatedBy TEXT,Version INTEGER,RawContent TEXT,EmbeddingModel TEXT,EmbeddingDimension INTEGER)')
            db.execute("INSERT INTO KnowledgeDocuments VALUES(1,2,1,'noi-quy-nha-tro-mau.md','ACTIVE','TENANT_BRANCH','system',1,'original content','old',2)")
            db.execute('CREATE TABLE KnowledgeChunks(Id INTEGER,DocumentId INTEGER,LandlordId INTEGER,BranchId INTEGER,Content TEXT,IsActive INTEGER,EmbeddingModel TEXT,EmbeddingDimension INTEGER,EmbeddingBlob BLOB,EmbeddedAt TEXT)')
            db.execute("INSERT INTO KnowledgeChunks VALUES(1,1,2,1,'original content',1,'old',2,X'0000803F00000000','old')")
            db.commit()
        return SimpleNamespace(services=root, archive_unmatched=True,apply=True,reembed=False,ollama='http://127.0.0.1:11434',model='bge-m3')

    def test_scope_changes_preserve_content_and_embeddings_and_are_idempotent(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder); args=self.fixture(root)
            with patch.object(repair,'ensure_offline'), patch.dict(repair.os.environ,{'LOCALAPPDATA':folder}):
                repair.maintain(args);repair.maintain(args)
            with closing(sqlite3.connect(root/'rag-service/rag.db')) as db:
                self.assertEqual((42,19,'original content','old',2), db.execute('SELECT LandlordId,BranchId,RawContent,EmbeddingModel,EmbeddingDimension FROM KnowledgeDocuments').fetchone())
                self.assertEqual((42,19,8), db.execute('SELECT LandlordId,BranchId,length(EmbeddingBlob) FROM KnowledgeChunks').fetchone())
            self.assertEqual(2,len(list((root/'RentalSystem/rag-backups').glob('*/rag.db'))))

    def test_chain_policy_keeps_inheritance_and_resolves_actual_owner_by_username(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder);args=self.fixture(root)
            (root/'auth-service').mkdir()
            with closing(sqlite3.connect(root/'auth-service/auth.db')) as db:
                db.execute('CREATE TABLE Users(Id INTEGER, Username TEXT, Role TEXT, IsDeleted INTEGER)')
                db.execute("INSERT INTO Users VALUES(5,'chutro2','LANDLORD',0)");db.commit()
            with closing(sqlite3.connect(root/'rag-service/rag.db')) as db:
                db.execute("UPDATE KnowledgeDocuments SET AccessScope='LANDLORD_ALL',BranchId=NULL,CreatedBy='chutro2'")
                db.execute('UPDATE KnowledgeChunks SET BranchId=NULL');db.commit()
            with patch.object(repair,'ensure_offline'),patch.dict(repair.os.environ,{'LOCALAPPDATA':folder}):
                repair.maintain(args)
            with closing(sqlite3.connect(root/'rag-service/rag.db')) as db:
                self.assertEqual((5,None,'ACTIVE','LANDLORD_ALL'),db.execute('SELECT LandlordId,BranchId,Status,AccessScope FROM KnowledgeDocuments').fetchone())
                self.assertEqual((5,None),db.execute('SELECT LandlordId,BranchId FROM KnowledgeChunks').fetchone())

    def test_embedding_failure_keeps_all_original_database_values(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder);args=self.fixture(root);args.reembed=True
            with patch.object(repair,'ensure_offline'),patch.dict(repair.os.environ,{'LOCALAPPDATA':folder}),patch.object(repair,'urlopen',side_effect=ConnectionError('offline')):
                with self.assertRaises(ConnectionError): repair.maintain(args)
            with closing(sqlite3.connect(root/'rag-service/rag.db')) as db:
                self.assertEqual((2,1,'old',2),db.execute('SELECT LandlordId,BranchId,EmbeddingModel,EmbeddingDimension FROM KnowledgeDocuments').fetchone())

if __name__ == '__main__': unittest.main()
