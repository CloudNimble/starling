// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Hosting;
using Starling.Js.Hosting.IndexedDb;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// Indexed Database API 3.0 through page script: databases, transactions,
/// keys, key ranges, indexes and cursors.
/// </summary>
[TestClass]
public sealed class IndexedDbTests
{
    private const string Spec = "IndexedDB";
    private const string Base = "https://w3c.github.io/IndexedDB/";
    private const string Lifetime = "2.7.2 Transaction lifecycle";
    private const string LifetimeUrl = Base + "#transaction-lifecycle";

    // open(name, version, upgrade, success) opens a database. attempt(f) gives
    // "ok" or the name of the error that f threw.
    private const string Prelude = """
        function openDb(name, version, upgrade, success) {
            var request = indexedDB.open(name, version);
            request.onupgradeneeded = function (e) { upgrade(request.result, request.transaction, e); };
            request.onsuccess = function () { success(request.result); };
            request.onerror = function () { log('open-error:' + request.error.name); };
            return request;
        }
        function attempt(f) {
            try { f(); return 'ok'; } catch (e) { return e.name; }
        }
        function walk(source, query, direction, done) {
            var out = [], request = source.openCursor(query, direction);
            request.onsuccess = function () {
                var cursor = request.result;
                if (cursor) { out.push(String(cursor.key) + cursor.primaryKey); cursor.continue(); } else { done(out.join(' ')); }
            };
        }
        """;

    private static string[] Run(string script)
    {
        using var page = new SessionPage();
        page.Run(Prelude + script);
        page.PumpUntilIdle();
        page.Errors.Should().BeEmpty();
        return page.Log;
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#interface-object", "3.7.1 Interface object")]
    public void Interfaces_are_exposed_and_cannot_be_constructed()
    {
        var log = Run("""
            var names = ['IDBFactory', 'IDBDatabase', 'IDBTransaction', 'IDBRequest', 'IDBObjectStore', 'IDBIndex',
                         'IDBCursor', 'IDBKeyRange', 'IDBRecord', 'DOMStringList'];
            log(names.map(function (n) { return attempt(function () { new window[n](); }); }).join(','));
            log([indexedDB instanceof IDBFactory, indexedDB === window.indexedDB,
                 Object.getPrototypeOf(IDBOpenDBRequest.prototype) === IDBRequest.prototype,
                 Object.getPrototypeOf(IDBCursorWithValue.prototype) === IDBCursor.prototype,
                 Object.getPrototypeOf(IDBRequest.prototype) === EventTarget.prototype,
                 Object.getPrototypeOf(IDBVersionChangeEvent.prototype) === Event.prototype].join('|'));
            """);

        log.Should().Equal(
            "TypeError,TypeError,TypeError,TypeError,TypeError,TypeError,TypeError,TypeError,TypeError,TypeError",
            "true|true|true|true|true|true");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-idbfactory-open", "4.3 The IDBFactory interface")]
    public void Open_runs_an_upgrade_for_a_new_database_then_succeeds()
    {
        var log = Run("""
            var r = indexedDB.open('db', 1);
            log([r instanceof IDBOpenDBRequest, r.readyState, r.source === null, r.transaction === null,
                 attempt(function () { return r.result; }), attempt(function () { return r.error; })].join('|'));
            r.onupgradeneeded = function (e) {
                var db = r.result;
                log(['upgrade', e instanceof IDBVersionChangeEvent, e.oldVersion, e.newVersion, db.version,
                     r.transaction.mode, r.readyState, e.isTrusted].join('|'));
                db.createObjectStore('s');
            };
            r.onsuccess = function (e) {
                var db = r.result;
                log(['success', db instanceof IDBDatabase, db.name, db.version, db.objectStoreNames.length,
                     db.objectStoreNames.item(0), db.objectStoreNames[0], db.objectStoreNames.contains('s'),
                     r.transaction === null, r.error === null].join('|'));
            };
            """);

        log.Should().Equal(
            "true|pending|true|true|InvalidStateError|InvalidStateError",
            "upgrade|true|0|1|1|versionchange|done|true",
            "success|true|db|1|1|s|s|true|true|true");
    }

    [SpecFact]
    [Spec(Spec, LifetimeUrl, Lifetime)]
    public void Transaction_commits_after_its_last_callback_and_the_data_persists()
    {
        var log = Run("""
            openDb('db', 1, function (db) { db.createObjectStore('s'); }, function (db) {
                var tx = db.transaction('s', 'readwrite');
                var put = tx.objectStore('s').put({ a: 1, list: [1, 2] }, 'k');
                put.onsuccess = function () { log('put:' + put.result); };
                tx.oncomplete = function (e) {
                    log('complete:' + e.bubbles);
                    var get = db.transaction('s').objectStore('s').get('k');
                    get.onsuccess = function () { log(JSON.stringify(get.result) + ':' + (get.result === get.result)); };
                };
            });
            """);

        log.Should().Equal("put:k", "complete:false", """{"a":1,"list":[1,2]}:true""");
    }

    [SpecFact]
    [Spec(Spec, LifetimeUrl, Lifetime)]
    public void Request_made_in_a_promise_reaction_inside_a_callback_runs()
    {
        var log = Run("""
            openDb('db', 1, function (db) { db.createObjectStore('s'); }, function (db) {
                var tx = db.transaction('s', 'readwrite');
                var store = tx.objectStore('s');
                store.put('a', 1).onsuccess = function () {
                    Promise.resolve().then(function () {
                        store.put('b', 2).onsuccess = function () { log('second'); };
                    });
                };
                Promise.resolve().then(function () { store.put('c', 3).onsuccess = function () { log('third'); }; });
                tx.oncomplete = function () {
                    var keys = db.transaction('s').objectStore('s').getAllKeys();
                    keys.onsuccess = function () { log('complete:' + keys.result.join(',')); };
                };
            });
            """);

        log.Should().Equal("third", "second", "complete:1,2,3");
    }

    [SpecFact]
    [Spec(Spec, LifetimeUrl, Lifetime)]
    public void Request_made_in_a_later_task_throws_TransactionInactiveError()
    {
        var log = Run("""
            openDb('db', 1, function (db) { db.createObjectStore('s'); }, function (db) {
                var tx = db.transaction('s', 'readwrite');
                var store = tx.objectStore('s');
                store.put('a', 1);
                setTimeout(function () {
                    try { store.put('b', 2); log('no error'); } catch (e) { log(e.name + ':' + (e instanceof DOMException)); }
                    var later = db.transaction('s', 'readwrite');
                    later.objectStore('s').put('c', 3).onsuccess = function () { log('later'); };
                }, 0);
            });
            """);

        log.Should().Equal("TransactionInactiveError:true", "later");
    }

    [SpecFact]
    [Spec(Spec, Base + "#fire-an-error-event", "5.10 Firing an error event")]
    public void Unhandled_request_error_bubbles_then_aborts_the_transaction()
    {
        var log = Run("""
            openDb('db', 1, function (db) { db.createObjectStore('s'); }, function (db) {
                var tx = db.transaction('s', 'readwrite');
                var store = tx.objectStore('s');
                store.add(1, 'k');
                var req = store.add(2, 'k');
                req.onerror = function (e) { log(['request', req.error.name, e.bubbles, e.cancelable, String(req.result)].join(':')); };
                tx.onerror = function (e) { log('tx:' + (e.target === req) + ':' + (e.currentTarget === tx)); };
                db.onerror = function (e) { log('db:' + (e.target === req)); };
                tx.onabort = function () { log('abort:' + tx.error.name + ':' + (tx.error === req.error)); };
                tx.oncomplete = function () { log('complete'); };
            });
            """);

        log.Should().Equal("request:ConstraintError:true:true:undefined", "tx:true:true", "db:true", "abort:ConstraintError:true");
    }

    [SpecFact]
    [Spec(Spec, Base + "#fire-an-error-event", "5.10 Firing an error event")]
    public void Prevented_request_error_lets_the_transaction_commit()
    {
        var log = Run("""
            openDb('db', 1, function (db) { db.createObjectStore('s'); }, function (db) {
                var tx = db.transaction('s', 'readwrite');
                var store = tx.objectStore('s');
                store.add(1, 'k');
                store.add(2, 'k').onerror = function (e) { e.preventDefault(); };
                tx.oncomplete = function () {
                    var get = db.transaction('s').objectStore('s').get('k');
                    get.onsuccess = function () { log('complete:' + get.result); };
                };
            });
            """);

        log.Should().Equal("complete:1");
    }

    [SpecFact]
    [Spec(Spec, Base + "#fire-a-success-event", "5.9 Firing a success event")]
    public void Exception_in_a_success_listener_aborts_the_transaction()
    {
        using var page = new SessionPage();
        page.Run(Prelude + """
            openDb('db', 1, function (db) { db.createObjectStore('s'); }, function (db) {
                var tx = db.transaction('s', 'readwrite');
                tx.objectStore('s').put('a', 1).onsuccess = function () { throw new Error('boom'); };
                tx.onabort = function () { log('abort:' + tx.error.name); };
                tx.oncomplete = function () { log('complete'); };
            });
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("abort:AbortError");
        page.Errors.Should().ContainSingle().Which.Should().Contain("boom");
    }

    [SpecFact]
    [Spec(Spec, Base + "#abort-a-transaction", "5.5 Aborting a transaction")]
    public void Abort_rolls_back_writes_and_fails_pending_requests()
    {
        var log = Run("""
            openDb('db', 1, function (db) { db.createObjectStore('s').put('old', 'k'); }, function (db) {
                var tx = db.transaction('s', 'readwrite');
                var store = tx.objectStore('s');
                var first = store.put('new', 'k');
                var pending = store.put('x', 'other');
                first.onsuccess = function () { tx.abort(); log('aborted:' + attempt(function () { tx.abort(); })); };
                pending.onerror = function (e) { log('pending:' + pending.error.name + ':' + pending.readyState); };
                tx.onabort = function () {
                    log('abort:' + tx.error);
                    var all = db.transaction('s').objectStore('s').getAll();
                    all.onsuccess = function () { log('left:' + all.result.join(',')); };
                };
            });
            """);

        log.Should().Equal("aborted:InvalidStateError", "pending:AbortError:done", "abort:null", "left:old");
    }

    [SpecFact]
    [Spec(Spec, Base + "#abort-an-upgrade-transaction", "5.8 Aborting an upgrade transaction")]
    public void Aborted_upgrade_reverts_version_and_schema()
    {
        var log = Run("""
            openDb('db', 1, function (db) { db.createObjectStore('keep').createIndex('i', 'x'); }, function (db) {
                db.close();
                var r = indexedDB.open('db', 2);
                r.onupgradeneeded = function () {
                    var up = r.result, keep = r.transaction.objectStore('keep');
                    up.createObjectStore('new');
                    keep.deleteIndex('i');
                    keep.name = 'renamed';
                    log('during:' + Array.from(up.objectStoreNames).join(',') + ':' + keep.indexNames.length);
                    r.transaction.abort();
                    log('after:' + up.version + ':' + Array.from(up.objectStoreNames).join(',') + ':' + keep.name + ':' + keep.indexNames.length);
                };
                r.onerror = function () {
                    log('error:' + r.error.name + ':' + r.result);
                    var again = indexedDB.open('db');
                    again.onsuccess = function () {
                        var d = again.result;
                        log('reopen:' + d.version + ':' + Array.from(d.objectStoreNames).join(','));
                    };
                };
            });
            """);

        log.Should().Equal("during:new,renamed:0", "after:1:keep:keep:1", "error:AbortError:undefined", "reopen:1:keep");
    }

    [SpecFact]
    [Spec(Spec, Base + "#compare-two-keys", "2.4 Keys")]
    public void Cmp_orders_numbers_dates_strings_binaries_then_arrays()
    {
        var log = Run("""
            function c(a, b) { return indexedDB.cmp(a, b); }
            log([c(1, 2), c(2, 1), c(1, 1), c(-0, 0), c(Infinity, new Date(0)), c(new Date(5), ''), c('b', 'a'),
                 c('z', new Uint8Array([0])), c(new ArrayBuffer(1), []), c([1], [1, 0]), c([2], [1, 9]),
                 c(new Uint8Array([1, 2]), new DataView(new Uint8Array([1, 3]).buffer)), c('\uD800', '￿'),
                 c(new Date(1), new Date(1))].join(','));
            """);

        log.Should().Equal("-1,1,0,0,-1,-1,1,-1,-1,-1,1,-1,-1,0");
    }

    [SpecFact]
    [Spec(Spec, Base + "#convert-value-to-key", "7.5 Convert a value to a key")]
    public void Values_that_are_not_keys_throw_DataError()
    {
        var log = Run("""
            var cyclic = [1]; cyclic.push(cyclic);
            var bad = [NaN, null, undefined, {}, new Date(NaN), true, cyclic, [1, {}], Symbol(), [, 1]];
            log(bad.map(function (k) { return attempt(function () { indexedDB.cmp(k, 1); }); }).join(','));
            log(attempt(function () { indexedDB.cmp(1); }));
            """);

        log.Should().Equal(
            "DataError,DataError,DataError,DataError,DataError,DataError,DataError,DataError,DataError,DataError",
            "TypeError");
    }

    [SpecFact]
    [Spec(Spec, Base + "#keyrange", "4.7 The IDBKeyRange interface")]
    public void Key_ranges_hold_their_bounds_and_reject_empty_ranges()
    {
        var log = Run("""
            var r = IDBKeyRange.bound(1, 5, true, false);
            log([r.lower, r.upper, r.lowerOpen, r.upperOpen, r.includes(1), r.includes(3), r.includes(5)].join('|'));
            var o = IDBKeyRange.only('a');
            log([o.lower, o.upper, o.lowerOpen, o.upperOpen, o.includes('a'), o.includes('b')].join('|'));
            var lb = IDBKeyRange.lowerBound(3), ub = IDBKeyRange.upperBound(3, true);
            log([lb.lower, lb.upper === undefined, lb.lowerOpen, lb.upperOpen, ub.lowerOpen, ub.upperOpen, ub.includes(3), ub.includes(-Infinity)].join('|'));
            log([attempt(function () { IDBKeyRange.bound(5, 1); }), attempt(function () { IDBKeyRange.bound(1, 1, true); }),
                 attempt(function () { IDBKeyRange.only({}); }), attempt(function () { r.includes(null); }),
                 attempt(function () { IDBKeyRange.lowerBound(NaN); }), attempt(function () { IDBKeyRange.bound(1, 1); })].join(','));
            """);

        log.Should().Equal(
            "1|5|true|false|false|true|true",
            "a|a|false|false|true|false",
            "3|true|false|true|true|true|false|true",
            "DataError,DataError,DataError,DataError,DataError,ok");
    }

    [SpecFact]
    [Spec(Spec, Base + "#iterate-a-cursor", "6.7 Iterate a cursor")]
    public void Index_cursors_walk_in_all_four_directions()
    {
        var log = Run("""
            openDb('db', 1, function (db) {
                var store = db.createObjectStore('s');
                store.createIndex('tag', 'tag');
                [['a', 1], ['b', 2], ['a', 3], ['c', 4], ['b', 5]].forEach(function (p) { store.put({ tag: p[0] }, p[1]); });
            }, function (db) {
                var index = db.transaction('s').objectStore('s').index('tag');
                walk(index, null, 'next', function (a) { log('next:' + a);
                walk(index, null, 'nextunique', function (b) { log('nextunique:' + b);
                walk(index, null, 'prev', function (c) { log('prev:' + c);
                walk(index, null, 'prevunique', function (d) { log('prevunique:' + d);
                walk(index, IDBKeyRange.bound('a', 'b', true), 'prev', function (e) { log('range:' + e); }); }); }); }); });
            });
            """);

        log.Should().Equal(
            "next:a1 a3 b2 b5 c4",
            "nextunique:a1 b2 c4",
            "prev:c4 b5 b2 a3 a1",
            "prevunique:c4 b2 a1",
            "range:b5 b2");
    }

    [SpecFact]
    [Spec(Spec, Base + "#cursor-interface", "4.8 The IDBCursor interface")]
    public void Cursor_continue_advance_and_continuePrimaryKey_move_to_the_requested_record()
    {
        var log = Run("""
            openDb('db', 1, function (db) {
                var store = db.createObjectStore('s');
                store.createIndex('tag', 'tag');
                for (var i = 1; i <= 10; i++) { store.put({ tag: i % 2 ? 'odd' : 'even' }, i); }
            }, function (db) {
                var store = db.transaction('s').objectStore('s');
                var seen = [], step = 0;
                var request = store.openCursor();
                request.onsuccess = function () {
                    var cursor = request.result;
                    if (!cursor) { log('store:' + seen.join(',')); return; }
                    seen.push(cursor.key);
                    step++;
                    if (step === 1) {
                        log([cursor instanceof IDBCursorWithValue, cursor.source === store, cursor.request === request, cursor.direction].join('|'));
                        cursor.continue(4);
                        log('twice:' + attempt(function () { cursor.continue(); }));
                    } else if (step === 2) {
                        log('backwards:' + attempt(function () { cursor.continue(4); }) + ':' + attempt(function () { cursor.continuePrimaryKey(5, 5); }) +
                            ':' + attempt(function () { cursor.advance(0); }) + ':' + attempt(function () { cursor.advance(-1); }));
                        cursor.advance(3);
                    } else {
                        cursor.continue();
                    }
                };
                var indexRequest = store.index('tag').openCursor();
                var jumped = false;
                indexRequest.onsuccess = function () {
                    var cursor = indexRequest.result;
                    if (!jumped) {
                        log('first:' + cursor.key + cursor.primaryKey + ':' + attempt(function () { cursor.continuePrimaryKey('even', 2); }));
                        jumped = true;
                        cursor.continuePrimaryKey('even', 5);
                    } else {
                        log('jumped:' + cursor.key + cursor.primaryKey);
                    }
                };
                var unique = store.index('tag').openCursor(null, 'nextunique');
                unique.onsuccess = function () {
                    if (unique.result) {
                        log('unique:' + attempt(function () { unique.result.continuePrimaryKey('odd', 1); }));
                    }
                };
            });
            """);

        log.Should().Equal(
            "true|true|true|next",
            "twice:InvalidStateError",
            "first:even2:DataError",
            "unique:InvalidAccessError",
            "backwards:DataError:InvalidAccessError:TypeError:TypeError",
            "jumped:even6",
            "store:1,4,7,8,9,10");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-idbcursor-update", "4.8 The IDBCursor interface")]
    public void Cursor_update_and_delete_change_the_store()
    {
        var log = Run("""
            openDb('db', 1, function (db) {
                var store = db.createObjectStore('s');
                store.put('v1', 1); store.put('v2', 2); store.put('v3', 3);
                db.createObjectStore('inline', { keyPath: 'id' }).put({ id: 1 });
            }, function (db) {
                var tx = db.transaction(['s', 'inline'], 'readwrite');
                var request = tx.objectStore('s').openCursor();
                request.onsuccess = function () {
                    var cursor = request.result;
                    if (!cursor) { return; }
                    if (cursor.key === 1) {
                        var update = cursor.update('changed');
                        update.onsuccess = function () { log('updated:' + update.result + ':' + (update.source === cursor)); };
                        log('value:' + cursor.value + ':' + attempt(function () { cursor.update(function () {}); }));
                    } else if (cursor.key === 2) {
                        cursor.delete().onsuccess = function (e) { log('deleted:' + e.target.result); };
                    }
                    cursor.continue();
                };
                var keyCursor = tx.objectStore('s').openKeyCursor();
                keyCursor.onsuccess = function () {
                    var cursor = keyCursor.result;
                    if (cursor && cursor.key === 1) {
                        log('keyCursor:' + ('value' in cursor) + ':' + attempt(function () { cursor.update('x'); }) + ':' + attempt(function () { cursor.delete(); }));
                    }
                };
                var inline = tx.objectStore('inline').openCursor();
                inline.onsuccess = function () {
                    if (inline.result) {
                        log('inline:' + attempt(function () { inline.result.update({ id: 2 }); }));
                    }
                };
                tx.oncomplete = function () {
                    var all = db.transaction('s').objectStore('s').getAll();
                    all.onsuccess = function () { log('left:' + all.result.join(',')); };
                    var read = db.transaction('s').objectStore('s').openCursor();
                    read.onsuccess = function () { log('readonly:' + attempt(function () { read.result.update('y'); }) + ':' + attempt(function () { read.result.delete(); })); };
                };
            });
            """);

        log.Should().Equal(
            "value:v1:DataCloneError",
            "keyCursor:false:InvalidStateError:InvalidStateError",
            "inline:DataError",
            "updated:1:true",
            "deleted:undefined",
            "left:changed,v3",
            "readonly:ReadOnlyError:ReadOnlyError");
    }

    [SpecFact]
    [Spec(Spec, Base + "#index-construct", "2.6 Index")]
    public void Unique_multiEntry_and_compound_indexes_index_their_records()
    {
        var log = Run("""
            openDb('db', 1, function (db) {
                var store = db.createObjectStore('people');
                store.createIndex('email', 'email', { unique: true });
                store.createIndex('tags', 'tags', { multiEntry: true });
                store.createIndex('name', ['last', 'first']);
            }, function (db) {
                var tx = db.transaction('people', 'readwrite');
                var store = tx.objectStore('people');
                store.put({ email: 'a@x', tags: ['red', 'blue', 'red'], last: 'Doe', first: 'Jane' }, 1);
                store.put({ email: 'b@x', tags: ['blue'], last: 'Doe', first: 'John' }, 2);
                store.put({ email: 'c@x', tags: 'green' }, 3);
                var clash = store.put({ email: 'a@x' }, 4);
                clash.onerror = function (e) { log('clash:' + clash.error.name); e.preventDefault(); };
                var index = store.index('name');
                log([index.unique, index.multiEntry, index.objectStore === store, JSON.stringify(index.keyPath), index.keyPath === index.keyPath,
                     Array.from(store.indexNames).join(',')].join('|'));
                store.index('tags').count('red').onsuccess = function (e) { log('red:' + e.target.result); };
                store.index('tags').getAllKeys('blue').onsuccess = function (e) { log('blue:' + e.target.result.join(',')); };
                index.get(['Doe', 'John']).onsuccess = function (e) { log('john:' + e.target.result.email); };
                index.getKey(IDBKeyRange.lowerBound(['Doe'])).onsuccess = function (e) { log('first:' + e.target.result); };
                store.index('email').getAll().onsuccess = function (e) { log('emails:' + e.target.result.map(function (r) { return r.email; }).join(',')); };
                store.index('name').count().onsuccess = function (e) { log('named:' + e.target.result); };
            });
            """);

        log.Should().Equal(
            """false|false|true|["last","first"]|true|email,name,tags""",
            "clash:ConstraintError",
            "red:1",
            "blue:1,2",
            "john:b@x",
            "first:1",
            "emails:a@x,b@x,c@x",
            "named:2");
    }

    [SpecFact]
    [Spec(Spec, Base + "#create-a-request-to-retrieve-multiple-items", "5.12 Creating a request to retrieve multiple items")]
    public void GetAll_accepts_a_range_and_count_or_an_options_dictionary()
    {
        var log = Run("""
            openDb('db', 1, function (db) {
                var store = db.createObjectStore('s');
                for (var i = 1; i <= 5; i++) { store.put('v' + i, i); }
            }, function (db) {
                var store = db.transaction('s').objectStore('s');
                function show(label, request) {
                    request.onsuccess = function () {
                        log(label + ':' + request.result.map(function (r) {
                            return r instanceof IDBRecord ? r.key + '/' + r.primaryKey + '/' + r.value : r;
                        }).join(','));
                    };
                }
                show('all', store.getAll());
                show('range', store.getAll(IDBKeyRange.bound(2, 4)));
                show('count', store.getAll(null, 2));
                show('key', store.getAll(3));
                show('options', store.getAll({ query: IDBKeyRange.lowerBound(2), direction: 'prev', count: 2 }));
                show('empty', store.getAll({}));
                show('keys', store.getAllKeys(undefined, 3));
                show('records', store.getAllRecords({ direction: 'prev', count: 1 }));
                log([attempt(function () { store.getAll(undefined, -1); }), attempt(function () { store.getAll({ count: -1 }); }),
                     attempt(function () { store.getAll({ direction: 'sideways' }); }), attempt(function () { store.getAll(new Date(NaN)); }),
                     attempt(function () { store.getAllRecords(5); })].join(','));
            });
            """);

        log.Should().Equal(
            "TypeError,TypeError,TypeError,DataError,TypeError",
            "all:v1,v2,v3,v4,v5",
            "range:v2,v3,v4",
            "count:v1,v2",
            "key:v3",
            "options:v5,v4",
            "empty:v1,v2,v3,v4,v5",
            "keys:1,2,3",
            "records:5/5/v5");
    }

    [SpecFact]
    [Spec(Spec, Base + "#key-generator-construct", "2.11 Key generators")]
    public void Key_generator_issues_keys_injects_them_and_rolls_back_on_abort()
    {
        var log = Run("""
            openDb('db', 1, function (db) {
                db.createObjectStore('auto', { keyPath: 'id', autoIncrement: true });
                db.createObjectStore('out', { autoIncrement: true });
            }, function (db) {
                var tx = db.transaction(['auto', 'out'], 'readwrite');
                var auto = tx.objectStore('auto'), out = tx.objectStore('out');
                var results = [auto.add({ name: 'a' }), auto.put({ id: 10, name: 'b' }), auto.add({ name: 'c' }),
                               out.add('x'), out.add('y', 5), out.add('z')];
                auto.get(11).onsuccess = function (e) { log('injected:' + JSON.stringify(e.target.result)); };
                tx.oncomplete = function () {
                    log('keys:' + results.map(function (r) { return r.result; }).join(','));
                    var aborted = db.transaction('out', 'readwrite');
                    aborted.objectStore('out').add('w').onsuccess = function (e) { log('before-abort:' + e.target.result); aborted.abort(); };
                    aborted.onabort = function () {
                        db.transaction('out', 'readwrite').objectStore('out').add('q').onsuccess = function (e) { log('after-abort:' + e.target.result); };
                    };
                };
            });
            """);

        log.Should().Equal("""injected:{"name":"c","id":11}""", "keys:1,10,11,1,5,6", "before-abort:7", "after-abort:7");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-idbdatabase-createobjectstore", "4.4 The IDBDatabase interface")]
    public void Schema_methods_throw_the_errors_in_their_exception_tables()
    {
        var log = Run("""
            openDb('db', 1, function (db, tx) {
                var store = db.createObjectStore('s', { keyPath: 'k' });
                db.createObjectStore('other');
                log([attempt(function () { db.createObjectStore('s'); }),
                     attempt(function () { db.createObjectStore('x', { keyPath: 'a b' }); }),
                     attempt(function () { db.createObjectStore('x', { keyPath: [] }); }),
                     attempt(function () { db.createObjectStore('x', { keyPath: '', autoIncrement: true }); }),
                     attempt(function () { db.createObjectStore('x', { keyPath: ['a', 'b'], autoIncrement: true }); }),
                     attempt(function () { db.deleteObjectStore('nope'); }),
                     attempt(function () { db.transaction('s'); })].join(','));
                store.createIndex('i', 'v');
                log([attempt(function () { store.createIndex('i', 'w'); }),
                     attempt(function () { store.createIndex('m', ['a', 'b'], { multiEntry: true }); }),
                     attempt(function () { store.createIndex('bad', 'a-b'); }),
                     attempt(function () { store.index('none'); }),
                     attempt(function () { store.deleteIndex('none'); }),
                     attempt(function () { store.name = 'other'; }),
                     attempt(function () { tx.objectStore('none'); })].join(','));
                var temp = db.createObjectStore('temp');
                db.deleteObjectStore('temp');
                log([attempt(function () { temp.put(1, 1); }), attempt(function () { temp.createIndex('x', 'x'); }),
                     attempt(function () { tx.commit(); })].join(','));
            }, function (db) {
                log('closed-upgrade:' + attempt(function () { db.createObjectStore('late'); }));
            });
            """);

        log.Should().Equal(
            "ConstraintError,SyntaxError,SyntaxError,InvalidAccessError,InvalidAccessError,NotFoundError,InvalidStateError",
            "ConstraintError,InvalidAccessError,SyntaxError,NotFoundError,NotFoundError,ConstraintError,NotFoundError",
            "InvalidStateError,InvalidStateError,ok",
            "closed-upgrade:InvalidStateError");
    }

    [SpecFact]
    [Spec(Spec, Base + "#object-store-interface", "4.5 The IDBObjectStore interface")]
    public void Data_methods_throw_the_errors_in_their_exception_tables()
    {
        var log = Run("""
            openDb('db', 1, function (db) {
                db.createObjectStore('s');
                db.createObjectStore('inline', { keyPath: 'k' });
            }, function (db) {
                log([attempt(function () { db.transaction('none'); }), attempt(function () { db.transaction([]); }),
                     attempt(function () { db.transaction('s', 'versionchange'); }), attempt(function () { db.transaction('s', 'bogus'); }),
                     attempt(function () { db.transaction('s', 'readonly', { durability: 'fast' }); })].join(','));
                var ro = db.transaction(['s', 'inline']);
                var rw = db.transaction(['s', 'inline'], 'readwrite', { durability: 'relaxed' });
                var s = rw.objectStore('s'), inline = rw.objectStore('inline');
                log([ro.mode, rw.mode, rw.durability, ro.durability, attempt(function () { db.transaction('s').objectStore('inline'); })].join(','));
                log([attempt(function () { ro.objectStore('s').put(1, 1); }), attempt(function () { ro.objectStore('s').delete(1); }),
                     attempt(function () { ro.objectStore('s').clear(); }), attempt(function () { inline.put({ k: 1 }, 1); }),
                     attempt(function () { inline.put({ other: 1 }); }), attempt(function () { inline.put({ k: {} }); }),
                     attempt(function () { s.put('v'); }), attempt(function () { s.put('v', {}); }),
                     attempt(function () { s.put(function () {}, 1); }), attempt(function () { s.get(); }),
                     attempt(function () { s.get(null); }), attempt(function () { s.delete(undefined); }),
                     attempt(function () { s.getKey({}); }), attempt(function () { s.count(NaN); }),
                     attempt(function () { s.openCursor(null, 'up'); })].join(','));
                var get = s.get(1);
                log('pending:' + attempt(function () { return get.result; }) + ':' + get.readyState + ':' + (get.source === s) + ':' + (get.transaction === rw));
                rw.oncomplete = function () {
                    log('finished:' + attempt(function () { rw.commit(); }) + ':' + attempt(function () { rw.abort(); }) + ':' + attempt(function () { s.get(1); }));
                    db.close();
                    log('closed:' + attempt(function () { db.transaction('s'); }));
                    var lower = indexedDB.open('db', 1);
                    lower.onsuccess = function () {
                        lower.result.close();
                        var older = indexedDB.open('db', 0 + 1);
                        older.onsuccess = function () {
                            older.result.close();
                            log([attempt(function () { indexedDB.open('db', 0); }), attempt(function () { indexedDB.open('db', -1); }),
                                 attempt(function () { indexedDB.open('db', Math.pow(2, 53)); })].join(','));
                            var up = indexedDB.open('db', 3);
                            up.onsuccess = function () {
                                up.result.close();
                                var down = indexedDB.open('db', 2);
                                down.onerror = function (e) { log('down:' + down.error.name + ':' + (down.result === undefined)); e.preventDefault(); };
                            };
                        };
                    };
                };
            });
            """);

        log.Should().Equal(
            "NotFoundError,InvalidAccessError,TypeError,TypeError,TypeError",
            "readonly,readwrite,relaxed,default,NotFoundError",
            "ReadOnlyError,ReadOnlyError,ReadOnlyError,DataError,DataError,DataError,DataError,DataError,DataCloneError,TypeError,DataError,DataError,DataError,DataError,TypeError",
            "pending:InvalidStateError:pending:true:true",
            "finished:InvalidStateError:InvalidStateError:TransactionInactiveError",
            "closed:InvalidStateError",
            "TypeError,TypeError,TypeError",
            "down:VersionError:true");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-idbtransaction-commit", "4.9 The IDBTransaction interface")]
    public void Commit_ends_the_transaction_after_its_pending_requests()
    {
        var log = Run("""
            openDb('db', 1, function (db) { db.createObjectStore('s'); }, function (db) {
                var tx = db.transaction('s', 'readwrite');
                var store = tx.objectStore('s');
                store.put('a', 1).onsuccess = function () {
                    log('put:' + attempt(function () { store.put('b', 2); }));
                };
                tx.commit();
                log('after-commit:' + attempt(function () { store.put('c', 3); }));
                tx.oncomplete = function () { log('complete'); };
            });
            """);

        log.Should().Equal("after-commit:TransactionInactiveError", "put:TransactionInactiveError", "complete");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-idbfactory-databases", "4.3 The IDBFactory interface")]
    public void Databases_lists_names_and_versions_and_deleteDatabase_removes_one()
    {
        var log = Run("""
            openDb('one', 1, function () {}, function (one) {
                openDb('two', 3, function () {}, function (two) {
                    two.close();
                    indexedDB.databases().then(function (list) {
                        log('list:' + JSON.stringify(list));
                        one.onversionchange = function (e) { log('versionchange:' + e.oldVersion + ':' + e.newVersion); one.close(); };
                        var del = indexedDB.deleteDatabase('one');
                        del.onblocked = function () { log('blocked'); };
                        del.onsuccess = function (e) {
                            log('deleted:' + (e instanceof IDBVersionChangeEvent) + ':' + e.oldVersion + ':' + e.newVersion + ':' + del.result);
                            indexedDB.databases().then(function (left) { log('left:' + left.map(function (d) { return d.name; }).join(',')); });
                        };
                    });
                });
            });
            """);

        log.Should().Equal(
            """list:[{"name":"one","version":1},{"name":"two","version":3}]""",
            "versionchange:1:null",
            "deleted:true:1:null:undefined",
            "left:two");
    }

    [SpecFact]
    [Spec(Spec, Base + "#opening", "5.1 Opening a database connection")]
    public void Open_connection_in_another_page_blocks_an_upgrade_until_it_closes()
    {
        var state = WindowState.Create(SessionPage.Url);
        using var first = new SessionPage(state);
        using var second = new SessionPage(state);
        first.Run("""
            var request = indexedDB.open('shared', 1);
            request.onupgradeneeded = function () { request.result.createObjectStore('s').put('from first', 1); };
            request.onsuccess = function () {
                window.db = request.result;
                db.onversionchange = function (e) { log('versionchange:' + e.oldVersion + ':' + e.newVersion); };
            };
            """);
        PumpAll(first, second);
        second.Run("""
            var request = indexedDB.open('shared', 2);
            request.onblocked = function (e) { log('blocked:' + e.oldVersion + ':' + e.newVersion); };
            request.onupgradeneeded = function (e) { log('upgrade:' + e.oldVersion + ':' + e.newVersion); };
            request.onsuccess = function () {
                var get = request.result.transaction('s').objectStore('s').get(1);
                get.onsuccess = function () { log('read:' + get.result); };
            };
            """);
        PumpAll(first, second);
        var blockedLog = second.Log;
        first.Run("db.close();");
        PumpAll(first, second);

        first.Log.Should().Equal("versionchange:1:2");
        blockedLog.Should().Equal("blocked:1:2");
        second.Log.Should().Equal("blocked:1:2", "upgrade:1:2", "read:from first");
    }

    [SpecFact]
    [Spec(Spec, Base + "#opening", "5.1 Opening a database connection")]
    public void Page_that_goes_away_mid_open_does_not_block_another_page()
    {
        var state = WindowState.Create(SessionPage.Url);
        using var second = new SessionPage(state);
        using (var first = new SessionPage(state))
        {
            first.Run("""
                indexedDB.open('held', 1).onsuccess = function (e) { window.held = e.target.result; };
                """);
            PumpAll(first);
            second.Run("""
                var blocked = indexedDB.open('held', 2);
                blocked.onblocked = function () { log('blocked'); };
                blocked.onsuccess = function () { log('held:' + blocked.result.version); };
                """);
            PumpAll(first, second);
            first.Run("""
                indexedDB.open('fresh', 1);
                indexedDB.open('fresh', 1);
                """);
        }

        second.Run("""
            var fresh = indexedDB.open('fresh', 2);
            fresh.onupgradeneeded = function (e) { log('upgrade:' + e.oldVersion); };
            fresh.onsuccess = function () { log('fresh:' + fresh.result.version); };
            """);
        PumpAll(second);

        second.Log.Should().BeEquivalentTo("blocked", "held:2", "upgrade:0", "fresh:2");
    }

    [SpecFact]
    [Spec(Spec, Base + "#transaction-scheduling", "2.7.2 Transaction scheduling")]
    public void Overlapping_readwrite_transactions_run_in_creation_order()
    {
        var log = Run("""
            openDb('db', 1, function (db) { db.createObjectStore('a'); db.createObjectStore('b'); db.createObjectStore('c'); }, function (db) {
                var first = db.transaction('a', 'readwrite');
                var second = db.transaction(['a', 'b'], 'readwrite');
                var disjoint = db.transaction('c', 'readonly');
                first.objectStore('a').put('first', 1).onsuccess = function () { log('first-put'); };
                second.objectStore('a').get(1).onsuccess = function (e) { log('second-read:' + e.target.result); };
                disjoint.objectStore('c').count().onsuccess = function () { log('disjoint'); };
                first.oncomplete = function () { log('first-complete'); };
            });
            """);

        log.Should().Equal("first-put", "disjoint", "first-complete", "second-read:first");
    }

    [SpecFact]
    [Spec(Spec, Base + "#index-interface", "4.6 The IDBIndex interface")]
    public void Index_and_cursor_methods_check_the_transaction_and_the_source()
    {
        var log = Run("""
            openDb('db', 1, function (db) {
                var store = db.createObjectStore('s');
                store.createIndex('i', 'v');
                store.put({ v: 1 }, 1);
            }, function (db) {
                var tx = db.transaction('s', 'readwrite');
                var store = tx.objectStore('s'), index = store.index('i');
                var open = index.openCursor();
                open.onsuccess = function () { window.cursor = open.result; };
                tx.oncomplete = function () {
                    var methods = [
                        function () { index.get(1); }, function () { index.getKey(1); }, function () { index.getAll(); },
                        function () { index.getAllKeys(); }, function () { index.getAllRecords(); }, function () { index.count(); },
                        function () { index.openCursor(); }, function () { index.openKeyCursor(); },
                        function () { cursor.continue(); }, function () { cursor.advance(1); }, function () { cursor.update(1); },
                        function () { cursor.delete(); }];
                    log('inactive:' + methods.map(attempt).join(','));
                    db.close();
                    var up = indexedDB.open('db', 2);
                    up.onupgradeneeded = function () {
                        var upStore = up.transaction.objectStore('s'), upIndex = upStore.index('i');
                        upStore.deleteIndex('i');
                        log('deleted-index:' + [function () { upIndex.get(1); }, function () { upIndex.count(); },
                                                function () { upIndex.openCursor(); }, function () { upIndex.name = 'x'; }].map(attempt).join(','));
                    };
                };
            });
            """);

        log.Should().Equal(
            "inactive:TransactionInactiveError,TransactionInactiveError,TransactionInactiveError,TransactionInactiveError,TransactionInactiveError,TransactionInactiveError,TransactionInactiveError,TransactionInactiveError,TransactionInactiveError,TransactionInactiveError,TransactionInactiveError,TransactionInactiveError",
            "deleted-index:InvalidStateError,InvalidStateError,InvalidStateError,InvalidStateError");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-idbobjectstore-name", "4.5 The IDBObjectStore interface")]
    public void Renames_and_schema_changes_need_an_active_upgrade()
    {
        var log = Run("""
            openDb('db', 1, function (db, tx) {
                var store = db.createObjectStore('s');
                store.createIndex('a', 'a');
                var index = store.createIndex('b', 'b');
                log('clash:' + attempt(function () { index.name = 'a'; }));
                index.name = 'c';
                store.name = 'renamed';
                log('renamed:' + Array.from(db.objectStoreNames).join(',') + ':' + Array.from(store.indexNames).join(',') + ':' + store.index('c').name);
            }, function (db) {
                var tx = db.transaction('renamed', 'readwrite');
                var store = tx.objectStore('renamed');
                log('outside:' + [function () { store.name = 'x'; }, function () { store.index('a').name = 'x'; },
                                  function () { store.createIndex('x', 'x'); }, function () { store.deleteIndex('a'); },
                                  function () { db.deleteObjectStore('renamed'); }].map(attempt).join(','));
            });
            """);

        log.Should().Equal(
            "clash:ConstraintError",
            "renamed:renamed:a,c:c",
            "outside:InvalidStateError,InvalidStateError,InvalidStateError,InvalidStateError,InvalidStateError");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-idbobjectstore-createindex", "4.5 The IDBObjectStore interface")]
    public void Unique_index_over_duplicate_data_aborts_the_upgrade()
    {
        var log = Run("""
            openDb('db', 1, function (db) {
                var store = db.createObjectStore('s');
                store.put({ v: 1 }, 1);
                store.put({ v: 1 }, 2);
            }, function (db) {
                db.close();
                var up = indexedDB.open('db', 2);
                up.onupgradeneeded = function () {
                    up.transaction.objectStore('s').createIndex('v', 'v', { unique: true });
                    up.transaction.onabort = function () { log('abort:' + up.transaction.error.name); };
                };
                up.onerror = function () { log('open:' + up.error.name); };
            });
            """);

        log.Should().Equal("abort:ConstraintError", "open:AbortError");
    }

    [SpecFact]
    [Spec(Spec, Base + "#object-store-interface", "4.5 The IDBObjectStore interface")]
    public void Delete_clear_and_count_change_the_store_and_its_indexes()
    {
        var log = Run("""
            openDb('db', 1, function (db) {
                var store = db.createObjectStore('s');
                store.createIndex('v', 'v');
                for (var i = 1; i <= 6; i++) { store.put({ v: i % 3 }, i); }
            }, function (db) {
                var tx = db.transaction('s', 'readwrite');
                var store = tx.objectStore('s');
                store.delete(IDBKeyRange.bound(2, 4)).onsuccess = function (e) { log('delete:' + e.target.result); };
                store.count().onsuccess = function (e) { log('count:' + e.target.result); };
                store.index('v').count(0).onsuccess = function (e) { log('zeros:' + e.target.result); };
                var keys = [], cursor = store.index('v').openKeyCursor(null, 'prev');
                cursor.onsuccess = function () {
                    var c = cursor.result;
                    if (c) { keys.push(c.key + '/' + c.primaryKey); c.continue(); } else { log('index:' + keys.join(',')); }
                };
                tx.oncomplete = function () {
                    var aborted = db.transaction('s', 'readwrite');
                    aborted.objectStore('s').put({ v: 9 }, 9).onsuccess = function () { aborted.abort(); };
                    aborted.onabort = function () {
                        var next = db.transaction('s', 'readwrite'), s = next.objectStore('s');
                        s.index('v').count(9).onsuccess = function (e) { log('after-abort:' + e.target.result); };
                        s.clear().onsuccess = function (e) { log('clear:' + e.target.result); };
                        s.index('v').count().onsuccess = function (e) { log('cleared:' + e.target.result); };
                    };
                };
            });
            """);

        log.Should().Equal("delete:undefined", "count:3", "zeros:1", "index:2/5,1/1,0/6", "after-abort:0", "clear:undefined", "cleared:0");
    }

    [SpecFact]
    [Spec(Spec, Base + "#generate-a-key", "2.11 Key generators")]
    public void Key_generator_past_two_to_the_53_gives_ConstraintError()
    {
        var log = Run("""
            openDb('db', 1, function (db) { db.createObjectStore('s', { autoIncrement: true }); }, function (db) {
                var store = db.transaction('s', 'readwrite').objectStore('s');
                store.put('max', Math.pow(2, 53)).onsuccess = function (e) { log('explicit:' + (e.target.result === Math.pow(2, 53))); };
                var next = store.add('next');
                next.onerror = function (e) { log('generated:' + next.error.name); e.preventDefault(); };
            });
            """);

        log.Should().Equal("explicit:true", "generated:ConstraintError");
    }

    [SpecFact]
    [Spec(Spec, Base + "#opening", "5.1 Opening a database connection")]
    public void Closing_during_upgrade_fails_the_open_and_abort_bubbles_to_the_database()
    {
        var log = Run("""
            var first = indexedDB.open('closing', 1);
            first.onupgradeneeded = function () { first.result.close(); };
            first.onsuccess = function () { log('unexpected success'); };
            first.onerror = function (e) { log('close:' + first.error.name); e.preventDefault(); };
            openDb('db', 1, function (db) { db.createObjectStore('s'); }, function (db) {
                db.onabort = function (e) { log('db-abort:' + (e.target === tx) + ':' + e.bubbles); };
                var tx = db.transaction('s');
                tx.abort();
            });
            """);

        log.Should().Equal("close:AbortError", "db-abort:true:true");
    }

    [SpecFact]
    [Spec("storage", "https://storage.spec.whatwg.org/#obtain-a-storage-key", "obtain a storage key")]
    public void A_file_page_reads_its_database_after_a_reload_and_another_file_does_not()
    {
        var store = new IndexedDbStorage(new InMemoryIndexedDbStore());
        using (var first = new SessionPage(FileWindow("file:///tmp/one.html", store)))
        {
            first.Run(Prelude + """
                openDb('db', 1, function (db) { db.createObjectStore('s').put('kept', 'k'); }, function (db) { db.close(); log('written'); });
                """);
            first.PumpUntilIdle();
            first.Log.Should().Equal("written");
        }

        using var reloaded = new SessionPage(FileWindow("file:///tmp/one.html", store));
        using var other = new SessionPage(FileWindow("file:///tmp/two.html", store));
        const string Read = """
            openDb('db', 1, function () { log('fresh'); }, function (db) {
                if (!db.objectStoreNames.contains('s')) { return; }
                db.transaction('s').objectStore('s').get('k').onsuccess = function (e) { log('read:' + e.target.result); };
            });
            """;
        reloaded.Run(Prelude + Read);
        other.Run(Prelude + Read);
        reloaded.PumpUntilIdle();
        other.PumpUntilIdle();

        reloaded.Log.Should().Equal("read:kept");
        other.Log.Should().Equal("fresh");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-idbfactory-open", "4.3 The IDBFactory interface")]
    public void Opaque_origin_throws_SecurityError()
    {
        using var page = new SessionPage(WindowState.Create("data:text/html,page"));
        page.Run(Prelude + """
            log([attempt(function () { indexedDB.open('db'); }), attempt(function () { indexedDB.deleteDatabase('db'); })].join(','));
            indexedDB.databases().catch(function (e) { log('databases:' + e.name); });
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("SecurityError,SecurityError", "databases:SecurityError");
    }

    [SpecFact]
    [Spec(Spec, Base + "#factory-interface", "4.3 The IDBFactory interface")]
    public void Iframe_window_has_no_indexedDB()
    {
        var log = Run("""
            var frame = document.createElement('iframe');
            document.body.appendChild(frame);
            var child = frame.contentWindow;
            log([child.indexedDB === undefined, 'indexedDB' in child, typeof indexedDB].join('|'));
            """);

        log.Should().Equal("true|false|object");
    }

    [SpecFact]
    [Spec(Spec, Base + "#convert-value-to-key", "7.5 Convert a value to a key")]
    public void Deeply_nested_array_key_throws_DataError()
    {
        var log = Run("""
            var deep = [];
            for (var i = 0, inner = deep; i < 100000; i++) { var next = []; inner.push(next); inner = next; }
            log(attempt(function () { indexedDB.cmp(deep, 1); }));
            log(attempt(function () { IDBKeyRange.only(deep); }));
            """);

        log.Should().Equal("DataError", "DataError");
    }

    [SpecFact]
    [Spec(Spec, Base + "#valid-key-path", "2.5 Key path")]
    public void Long_key_path_and_deep_values_do_not_exhaust_the_stack()
    {
        var log = Run("""
            var parts = [];
            for (var i = 0; i < 100000; i++) { parts.push('a'); }
            var path = parts.join('.');
            var deep = {};
            for (var j = 0, inner = deep; j < 100000; j++) { inner.a = {}; inner = inner.a; }
            openDb('db', 1, function (db) {
                var store = db.createObjectStore('s', { keyPath: path });
                store.createIndex('i', [path, path]);
                log([store.keyPath.length, attempt(function () { store.put({ a: { a: 1 } }); }),
                     attempt(function () { store.put(deep); }) !== 'ok', attempt(function () { db.createObjectStore('t', { keyPath: path + '.' }); })].join(','));
            }, function () { log('opened'); });
            """);

        log.Should().Equal("199999,DataError,true,SyntaxError", "opened");
    }

    [SpecFact]
    [Spec(Spec, Base + "#retrieve-multiple-items-from-an-object-store", "6.2 Object store retrieval operations")]
    public void Huge_counts_cost_only_what_the_store_holds()
    {
        var log = Run("""
            openDb('db', 1, function (db) {
                var store = db.createObjectStore('s');
                store.createIndex('i', 'v');
                store.put({ v: 1 }, 1);
                store.put({ v: 2 }, 2);
            }, function (db) {
                var store = db.transaction('s').objectStore('s');
                var max = Math.pow(2, 32) - 1;
                store.getAll(null, max).onsuccess = function (e) { log('getAll:' + e.target.result.length); };
                store.index('i').getAllKeys({ count: max }).onsuccess = function (e) { log('index:' + e.target.result.length); };
                store.getAllRecords({ count: max, direction: 'prev' }).onsuccess = function (e) { log('records:' + e.target.result.length); };
                var cursor = store.openCursor();
                var advanced = false;
                cursor.onsuccess = function () {
                    if (!advanced) { advanced = true; cursor.result.advance(max); } else { log('advance:' + cursor.result); }
                };
            });
            """);

        log.Should().Equal("getAll:2", "index:2", "records:2", "advance:null");
    }

    [SpecFact]
    [Spec(Spec, Base + "#request-api", "4.1 The IDBRequest interface")]
    public void Result_values_keep_their_identity_until_they_change()
    {
        var log = Run("""
            openDb('db', 1, function (db) {
                var store = db.createObjectStore('s', { keyPath: ['a', 'b'] });
                store.put({ a: 1, b: 2 });
            }, function (db) {
                var store = db.transaction('s').objectStore('s');
                var request = store.openCursor();
                var previous;
                request.onsuccess = function () {
                    var cursor = request.result;
                    log([cursor.key === cursor.key, cursor.value === cursor.value, cursor.primaryKey === cursor.key,
                         JSON.stringify(cursor.key), store.keyPath === store.keyPath, request.result === request.result].join('|'));
                    var event = new IDBVersionChangeEvent('custom', { oldVersion: 2, newVersion: 3 });
                    var plain = new IDBVersionChangeEvent('plain');
                    log([event.oldVersion, event.newVersion, event.isTrusted, plain.oldVersion, String(plain.newVersion),
                         attempt(function () { new IDBVersionChangeEvent('x', { oldVersion: -1 }); })].join('|'));
                };
            });
            """);

        log.Should().Equal("true|true|false|[1,2]|true|true", "2|3|false|0|null|TypeError");
    }

    private static void PumpAll(params SessionPage[] pages)
    {
        for (var round = 0; round < 1_000; round++)
        {
            var busy = false;
            foreach (var page in pages)
            {
                busy |= page.Session.PumpOnce();
            }

            if (!busy)
            {
                return;
            }
        }

        throw new InvalidOperationException("The pages did not become idle.");
    }

    // A new window over the same stores, as a reload builds.
    private static WindowState FileWindow(string url, IndexedDbStorage store)
    {
        var history = new SessionHistory(SessionHistory.DefaultMaxEntries);
        history.Navigate(url, new DocumentRequest.Host());
        return new WindowState(new(), new(), new(), new(), history, store, new(), NavigationTiming.StartNow(NavigationTimingType.Navigate));
    }
}
