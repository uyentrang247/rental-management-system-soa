"""Offline RAG repair. Reads Room metadata only; writes only rag.db after backup.
No credentials, external packages, or content changes. Default is dry-run.
"""
import argparse
from contextlib import closing
from datetime import datetime, timezone
import json
import math
import os
from pathlib import Path
import re
import socket
import uuid
import sqlite3
import struct
import unicodedata
from urllib.request import Request, urlopen

# Exact street anchors from the shipped sample documents, never numeric DB IDs.
SAMPLE_ADDRESSES = {
    'noi-quy-nha-tro-mau.md': '170 An Duong Vuong',
    'noi-quy-anh-duong-ngo-may.md': '45 Ngo May',
    'noi-quy-binh-minh-ghenh-rang.md': '88 Han Mac Tu',
    'noi-quy-hoa-sen-xuan-dieu.md': '120 Xuan Dieu',
}

def normalize(value):
    value = unicodedata.normalize('NFD', value.lower().replace('đ', 'd'))
    return re.sub(r'[^a-z0-9]+', ' ', ''.join(c for c in value if unicodedata.category(c) != 'Mn')).strip()

def resolve_binding(branches, address):
    anchor = normalize(address)
    matches = [b for b in branches if (' ' + normalize(b['Address']) + ' ').startswith(' ' + anchor + ' ')]
    if len(matches) > 1:
        raise ValueError('Ambiguous branch address; explicit reconciliation required: ' + address)
    return (matches[0]['LandlordId'], matches[0]['Id']) if matches else None

def validate_vectors(vectors, count):
    if len(vectors) != count or not vectors:
        raise ValueError('Embedding count mismatch')
    dimension = len(vectors[0])
    result = []
    for vector in vectors:
        if dimension == 0 or len(vector) != dimension or not all(isinstance(x, (int, float)) and math.isfinite(x) for x in vector):
            raise ValueError('Invalid embedding dimension or values')
        length = math.sqrt(sum(x*x for x in vector))
        if not math.isfinite(length) or length == 0:
            raise ValueError('Zero/invalid embedding')
        result.append([x/length for x in vector])
    return result

def connect_readonly(path):
    connection = sqlite3.connect(Path(path).resolve().as_uri() + '?mode=ro', uri=True)
    connection.row_factory = sqlite3.Row
    return connection

def ensure_offline():
    for port in (5002, 5006):
        with socket.socket() as sock:
            sock.settimeout(0.3)
            if sock.connect_ex(('127.0.0.1', port)) == 0:
                raise RuntimeError(f'Stop Room/RAG services before maintenance (port {port})')

def maintain(args):
    ensure_offline()
    root = args.services.resolve()
    rag_path = root / 'rag-service' / 'rag.db'
    with closing(connect_readonly(root / 'room-service' / 'room.db')) as room:
        branches = [dict(r) for r in room.execute('SELECT Id, LandlordId, Address FROM Branches WHERE IsDeleted=0')]
    with closing(connect_readonly(rag_path)) as source:
        docs = [dict(r) for r in source.execute("SELECT * FROM KnowledgeDocuments WHERE Status='ACTIVE'")]
        plan = []
        for doc in docs:
            address = SAMPLE_ADDRESSES.get(doc['FileName'])
            if not address or doc['AccessScope'] == 'SYSTEM_PUBLIC':
                continue
            # Never automatically rewrite independently uploaded documents.
            if doc['CreatedBy'] not in ('chutro', 'chutro2', 'chutro3', 'system') or doc['Version'] != 1:
                raise ValueError('Sample file was customized; manual binding required: ' + str(doc['Id']))
            if doc['AccessScope'] == 'LANDLORD_ALL' and doc['BranchId'] is None:
                # Chain policies follow their verified owner, never a street/branch.
                with closing(connect_readonly(root / 'auth-service' / 'auth.db')) as auth:
                    owners = auth.execute("SELECT Id FROM Users WHERE Username=? AND Role='LANDLORD' AND IsDeleted=0", (doc['CreatedBy'],)).fetchall()
                if len(owners) != 1:
                    raise ValueError('Cannot uniquely verify chain policy owner: ' + doc['CreatedBy'])
                binding = (owners[0]['Id'], None)
            else:
                binding = resolve_binding(branches, address)
            if binding is None and not args.archive_unmatched:
                raise ValueError('No matching branch for ' + address + '; review --archive-unmatched')
            if binding != (doc['LandlordId'], doc['BranchId']):
                plan.append((doc['Id'], binding))
        print(json.dumps({'bindings': [{'documentId': i, 'target': b or 'ARCHIVED'} for i, b in plan]}, ensure_ascii=True), flush=True)
        if not args.apply:
            print('DRY RUN: no database changes.'); return
        backup_dir = Path(os.environ.get('LOCALAPPDATA', str(Path.home()))) / 'RentalSystem' / 'rag-backups' / (datetime.now(timezone.utc).strftime('%Y%m%d-%H%M%S-%f') + '-' + uuid.uuid4().hex[:8])
        backup_dir.mkdir(parents=True)
        with closing(sqlite3.connect(backup_dir / 'rag.db')) as destination:
            source.backup(destination)
        print('Backup: ' + str(backup_dir), flush=True)
        excluded = {i for i, binding in plan if binding is None}
        chunks = [dict(r) for r in source.execute("SELECT c.* FROM KnowledgeChunks c JOIN KnowledgeDocuments d ON d.Id=c.DocumentId WHERE c.IsActive=1 AND d.Status='ACTIVE'") if r['DocumentId'] not in excluded]
    # All vectors validated before any write, so an offline model cannot erase good embeddings.
    embeddings = []
    if args.reembed:
        if not args.ollama.startswith(('http://127.0.0.1:', 'http://localhost:')):
            raise ValueError('Only local Ollama is allowed by this offline maintenance tool')
        for start in range(0, len(chunks), 4):
            batch = chunks[start:start+4]
            payload = json.dumps({'model': args.model, 'input': [c['Content'] for c in batch], 'keep_alive': '30m'}).encode()
            request = Request(args.ollama.rstrip('/') + '/api/embed', payload, {'Content-Type': 'application/json'})
            with urlopen(request, timeout=600) as response:
                vectors = validate_vectors(json.load(response).get('embeddings', []), len(batch))
            if embeddings and len(vectors[0]) != len(embeddings[0]):
                raise ValueError('Model dimension changed between batches')
            embeddings.extend(vectors)
            print(f'Embedded {len(embeddings)}/{len(chunks)}', flush=True)
    ensure_offline()
    with closing(sqlite3.connect(rag_path)) as db:
        db.execute('BEGIN IMMEDIATE')
        for doc_id, binding in plan:
            if binding:
                db.execute('UPDATE KnowledgeDocuments SET LandlordId=?,BranchId=? WHERE Id=?', (*binding, doc_id))
                db.execute('UPDATE KnowledgeChunks SET LandlordId=?,BranchId=? WHERE DocumentId=?', (*binding, doc_id))
            else:
                db.execute("UPDATE KnowledgeDocuments SET Status='ARCHIVED' WHERE Id=?", (doc_id,))
                db.execute('UPDATE KnowledgeChunks SET IsActive=0 WHERE DocumentId=?', (doc_id,))
        if embeddings:
            timestamp = datetime.now(timezone.utc).isoformat()
            for chunk, vector in zip(chunks, embeddings):
                db.execute('UPDATE KnowledgeChunks SET EmbeddingModel=?,EmbeddingDimension=?,EmbeddingBlob=?,EmbeddedAt=? WHERE Id=?',
                    (args.model, len(vector), struct.pack('<' + 'f'*len(vector), *vector), timestamp, chunk['Id']))
            for doc_id in {c['DocumentId'] for c in chunks}:
                db.execute('UPDATE KnowledgeDocuments SET EmbeddingModel=?,EmbeddingDimension=? WHERE Id=?', (args.model, len(embeddings[0]), doc_id))
        db.commit()
    print(f'Applied {len(plan)} binding changes; embedded {len(embeddings)} chunks. Content, IDs, versions and chat history preserved.')

if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--services', type=Path, default=Path(__file__).resolve().parents[2] / 'services')
    parser.add_argument('--apply', action='store_true')
    parser.add_argument('--archive-unmatched', action='store_true')
    parser.add_argument('--reembed', action='store_true')
    parser.add_argument('--model', default='bge-m3')
    parser.add_argument('--ollama', default='http://127.0.0.1:11434')
    maintain(parser.parse_args())
