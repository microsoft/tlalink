use std::{
    collections::BTreeMap,
    path::{Path, PathBuf},
};

use anyhow::{Context, Result, bail};
use ra_ap_hir::{HirDisplay, Semantics};
use ra_ap_ide::{Analysis, AnalysisHost, FilePosition, MonikerResult};
use ra_ap_load_cargo::{LoadCargoConfig, ProcMacroServerChoice, load_workspace_at};
use ra_ap_project_model::{CargoConfig, CargoFeatures, RustLibSource};
use ra_ap_syntax::ast::HasName;
use ra_ap_syntax::{AstNode, TextRange, TextSize, ast};
use ra_ap_vfs::{AbsPathBuf, FileId, Vfs, VfsPath};
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Request {
    schema_version: u32,
    kind: String,
    manifest: PathBuf,
    sources: Vec<PathBuf>,
    features: Vec<String>,
    no_default_features: bool,
    target: Option<String>,
}

#[derive(Clone, Serialize)]
struct Location {
    path: String,
    line: u32,
    column: u32,
    end_line: u32,
    end_column: u32,
}

#[derive(Serialize)]
struct Symbol {
    id: String,
    name: String,
    kind: String,
    signature: Option<String>,
    location: Location,
    parent: Option<String>,
}

#[derive(Serialize)]
struct Reference {
    target: String,
    member: Option<String>,
    expression: String,
    location: Location,
}

#[derive(Serialize)]
struct Call {
    caller: String,
    target: Option<String>,
    dispatch: String,
    expression: String,
    location: Location,
    in_nested_function: bool,
}

#[derive(Serialize)]
struct Member {
    symbol: String,
    calls: Vec<Call>,
    awaits: Vec<Location>,
}

#[derive(Serialize)]
struct Response {
    schema_version: u32,
    kind: &'static str,
    status: &'static str,
    analyzer_version: &'static str,
    symbols: Vec<Symbol>,
    members: Vec<Member>,
    references: Vec<Reference>,
    inputs: BTreeMap<String, String>,
    diagnostics: Vec<String>,
    limitations: Vec<&'static str>,
    inactive: Vec<Location>,
}

fn coordinate(text: &str, offset: TextSize) -> Result<(u32, u32)> {
    let offset = u32::from(offset) as usize;
    let prefix = text.get(..offset).context("Invalid UTF-8 source offset")?;
    let line = prefix.bytes().filter(|b| *b == b'\n').count() + 1;
    let tail = prefix.rsplit('\n').next().unwrap();
    Ok((
        u32::try_from(line)?,
        u32::try_from(tail.encode_utf16().count() + 1)?,
    ))
}

fn location(path: &Path, text: &str, range: TextRange) -> Result<Location> {
    let (line, column) = coordinate(text, range.start())?;
    let (end_line, end_column) = coordinate(text, range.end())?;
    Ok(Location {
        path: path
            .to_str()
            .context("Non-Unicode Rust source path")?
            .to_owned(),
        line,
        column,
        end_line,
        end_column,
    })
}

fn identity(analysis: &Analysis, file_id: FileId, offset: TextSize) -> Result<Option<String>> {
    let monikers = analysis
        .moniker(FilePosition { file_id, offset })
        .map_err(|_| anyhow::anyhow!("Rust semantic query canceled"))?;
    let globals: Vec<_> = monikers
        .iter()
        .flat_map(|range| &range.info)
        .filter_map(|result| match result {
            MonikerResult::Moniker(moniker) => Some(moniker),
            MonikerResult::Local { .. } => None,
        })
        .collect();
    match globals.as_slice() {
        [moniker] => {
            let components: Vec<_> = moniker
                .identifier
                .description
                .iter()
                .map(|d| (format!("{:?}", d.desc), &d.name))
                .collect();
            Ok(Some(serde_json::to_string(&(
                &moniker.identifier.crate_name,
                components,
            ))?))
        }
        [] => Ok(None),
        _ => bail!(
            "Ambiguous non-local Rust declaration moniker at byte {}",
            u32::from(offset)
        ),
    }
}

fn analyze(request: Request) -> Result<Response> {
    if request.schema_version != 4
        || request.kind != "rust-source-request"
        || request.sources.is_empty()
    {
        bail!("Expected schema-4 rust-source-request with explicit sources");
    }
    if !request.manifest.is_absolute() || request.sources.iter().any(|p| !p.is_absolute()) {
        bail!("Rust source requests require absolute paths");
    }
    let config = CargoConfig {
        all_targets: false,
        sysroot: Some(RustLibSource::Discover),
        features: CargoFeatures::Selected {
            features: request.features,
            no_default_features: request.no_default_features,
        },
        target: request.target,
        metadata_extra_args: vec!["--offline".into(), "--locked".into()],
        extra_args: vec!["--offline".into(), "--locked".into()],
        ..CargoConfig::default()
    };
    let load = LoadCargoConfig {
        load_out_dirs_from_check: false,
        with_proc_macro_server: ProcMacroServerChoice::None,
        prefill_caches: false,
        num_worker_threads: 1,
        proc_macro_processes: 1,
    };
    let (db, vfs, _) = load_workspace_at(&request.manifest, &config, &load, &|_| {})?;
    let host = AnalysisHost::with_database(db);
    let analysis = host.analysis();
    ra_ap_hir::attach_db(host.raw_database(), || -> Result<Response> {
        let sema = Semantics::new(host.raw_database());
        let mut response = Response {
            schema_version: 4,
            kind: "rust-source-native",
            status: "ready",
            analyzer_version: env!("TLALINK_RUST_ANALYZER_VERSION"),
            symbols: Vec::new(),
            members: Vec::new(),
            references: Vec::new(),
            inputs: BTreeMap::new(),
            diagnostics: Vec::new(),
            inactive: Vec::new(),
            limitations: vec![
                "Static rust-analyzer resolution, not observed compiler execution or runtime dispatch.",
                "Build scripts and procedural macros are disabled; their generated context is unsupported.",
                "Macro-generated declarations, local functions and implicit Drop/awaiter/operator calls are not inventoried.",
                "No Roslyn-equivalent CFG/dominance, exception-flow, alias, atomicity or refinement proof.",
                "This inventory does not establish source compilability or complete body type-checking diagnostics.",
                "Monikers identify native declarations; source positions use one-based UTF-16 columns.",
            ],
        };
        pin_inputs(&analysis, &vfs, &mut response.inputs)?;
        for path in request.sources {
            let vpath = VfsPath::from(AbsPathBuf::assert_utf8(path.clone()));
            let (file_id, _) = vfs
                .file_id(&vpath)
                .context("Selected source was not loaded in the Cargo context")?;
            let text = analysis
                .file_text(file_id)
                .map_err(|_| anyhow::anyhow!("Rust source query canceled"))?;
            let tree = sema.parse_guess_edition(file_id);
            let mut diagnostics = Vec::new();
            for module in sema.file_to_module_defs(file_id) {
                module.diagnostics(host.raw_database(), &mut diagnostics, false);
            }
            let mut inactive = Vec::new();
            for diagnostic in diagnostics {
                match diagnostic {
                    ra_ap_hir::AnyDiagnostic::InactiveCode(diagnostic) => {
                        let range = sema.diagnostics_display_range(diagnostic.node);
                        if range.file_id == file_id {
                            inactive.push(range.range);
                            response.inactive.push(location(&path, &text, range.range)?);
                        }
                    }
                    diagnostic => response.diagnostics.push(format!("{diagnostic:?}")),
                }
            }
            for node in tree.syntax().descendants() {
                if inactive
                    .iter()
                    .any(|range| range.contains_range(node.text_range()))
                {
                    continue;
                }
                let declared = if let Some(function) = ast::Fn::cast(node.clone()) {
                    if node
                        .ancestors()
                        .skip(1)
                        .any(|n| ast::Fn::can_cast(n.kind()))
                    {
                        continue;
                    }
                    function.name().map(|name| {
                        (
                            name.syntax().text_range(),
                            name.text().to_string(),
                            "function",
                        )
                    })
                } else if let Some(item) = ast::Struct::cast(node.clone()) {
                    item.name().map(|name| {
                        (
                            name.syntax().text_range(),
                            name.text().to_string(),
                            "struct",
                        )
                    })
                } else if let Some(item) = ast::Enum::cast(node.clone()) {
                    item.name()
                        .map(|name| (name.syntax().text_range(), name.text().to_string(), "enum"))
                } else if let Some(item) = ast::Trait::cast(node.clone()) {
                    item.name()
                        .map(|name| (name.syntax().text_range(), name.text().to_string(), "trait"))
                } else if let Some(item) = ast::RecordField::cast(node.clone()) {
                    item.name()
                        .map(|name| (name.syntax().text_range(), name.text().to_string(), "field"))
                } else if let Some(item) = ast::TypeAlias::cast(node.clone()) {
                    item.name().map(|name| {
                        (
                            name.syntax().text_range(),
                            name.text().to_string(),
                            "type-alias",
                        )
                    })
                } else {
                    None
                };
                let Some((name_range, name, kind)) = declared else {
                    continue;
                };
                let Some(id) = identity(&analysis, file_id, name_range.start())? else {
                    response
                        .diagnostics
                        .push(format!("No native moniker for {kind} {name}"));
                    continue;
                };
                let mut signature = None;
                if let Some(field) = ast::RecordField::cast(node.clone()) {
                    if let (Some(definition), Some(module)) =
                        (sema.to_def(&field), sema.file_to_module_def(file_id))
                    {
                        let target = ra_ap_hir::DisplayTarget::from_crate(
                            host.raw_database(),
                            module.krate(host.raw_database()).base(),
                        );
                        signature = Some(
                            definition
                                .ty(host.raw_database())
                                .display(host.raw_database(), target)
                                .to_string(),
                        );
                    } else {
                        response
                            .diagnostics
                            .push(format!("Unresolved field definition: {id}"));
                    }
                }
                if let Some(function) = ast::Fn::cast(node.clone()) {
                    if let Some(definition) = sema.to_def(&function) {
                        let target = ra_ap_hir::DisplayTarget::from_crate(
                            host.raw_database(),
                            definition
                                .module(host.raw_database())
                                .krate(host.raw_database())
                                .base(),
                        );
                        signature = Some(
                            definition
                                .fn_ptr_type(host.raw_database())
                                .display(host.raw_database(), target)
                                .to_string(),
                        );
                    } else {
                        response
                            .diagnostics
                            .push(format!("Unresolved function definition: {id}"));
                    }
                    let mut member = Member {
                        symbol: id.clone(),
                        calls: Vec::new(),
                        awaits: Vec::new(),
                    };
                    if let Some(body) = function.body() {
                        for child in body.syntax().descendants() {
                            if inactive
                                .iter()
                                .any(|range| range.contains_range(child.text_range()))
                            {
                                continue;
                            }
                            if let Some(awaited) = ast::AwaitExpr::cast(child.clone()) {
                                member.awaits.push(location(
                                    &path,
                                    &text,
                                    awaited.syntax().text_range(),
                                )?);
                            }
                            let called =
                                if let Some(call) = ast::MethodCallExpr::cast(child.clone()) {
                                    call.name_ref()
                                        .map(|name| (name.syntax().text_range().start(), "method"))
                                } else if let Some(call) = ast::CallExpr::cast(child.clone()) {
                                    call.expr()
                                        .and_then(|expr| ast::PathExpr::cast(expr.syntax().clone()))
                                        .and_then(|expr| expr.path())
                                        .and_then(|path| path.segment())
                                        .and_then(|segment| segment.name_ref())
                                        .map(|name| (name.syntax().text_range().start(), "direct"))
                                        .or(Some((child.text_range().start(), "unresolved")))
                                } else {
                                    None
                                };
                            if let Some((offset, dispatch)) = called {
                                let target = identity(&analysis, file_id, offset)?;
                                if target.is_none() {
                                    response
                                        .diagnostics
                                        .push(format!("Unresolved explicit call in {id}"));
                                }
                                let nested = child
                                    .ancestors()
                                    .take_while(|n| n != function.syntax())
                                    .any(|n| {
                                        ast::ClosureExpr::can_cast(n.kind())
                                            || ast::Fn::can_cast(n.kind())
                                    });
                                member.calls.push(Call {
                                    caller: id.clone(),
                                    target,
                                    dispatch: dispatch.to_owned(),
                                    expression: child.to_string(),
                                    location: location(&path, &text, child.text_range())?,
                                    in_nested_function: nested,
                                });
                            }
                        }
                    }
                    response.members.push(member);
                }
                response.symbols.push(Symbol {
                    id,
                    name,
                    kind: kind.to_owned(),
                    signature,
                    location: location(&path, &text, node.text_range())?,
                    parent: {
                        let ancestor = node.ancestors().skip(1).find_map(|node| {
                            if let Some(item) = ast::Struct::cast(node.clone()) {
                                item.name()
                            } else if let Some(item) = ast::Trait::cast(node.clone()) {
                                item.name()
                            } else if let Some(item) = ast::Enum::cast(node) {
                                item.name()
                            } else {
                                None
                            }
                        });
                        match ancestor {
                            Some(name) => {
                                identity(&analysis, file_id, name.syntax().text_range().start())?
                            }
                            None => None,
                        }
                    },
                });
            }
            for name in tree.syntax().descendants().filter_map(ast::NameRef::cast) {
                if inactive
                    .iter()
                    .any(|range| range.contains_range(name.syntax().text_range()))
                {
                    continue;
                }
                if let Some(target) =
                    identity(&analysis, file_id, name.syntax().text_range().start())?
                {
                    let owner = name
                        .syntax()
                        .ancestors()
                        .find_map(ast::Fn::cast)
                        .and_then(|function| function.name());
                    let member = match owner {
                        Some(owner) => {
                            identity(&analysis, file_id, owner.syntax().text_range().start())?
                        }
                        None => None,
                    };
                    response.references.push(Reference {
                        target,
                        member,
                        expression: name.text().to_string(),
                        location: location(&path, &text, name.syntax().text_range())?,
                    });
                }
            }
        }
        response.symbols.sort_by(|a, b| a.id.cmp(&b.id));
        if response
            .symbols
            .windows(2)
            .any(|pair| pair[0].id == pair[1].id)
        {
            bail!("Duplicate native Rust declaration identities");
        }
        if !response.diagnostics.is_empty() {
            response.status = "incomplete";
        }
        Ok(response)
    })
}

fn pin_inputs(analysis: &Analysis, vfs: &Vfs, pins: &mut BTreeMap<String, String>) -> Result<()> {
    for (file_id, path) in vfs.iter() {
        let Some(path) = path.as_path() else {
            bail!("Virtual Rust input is unsupported")
        };
        let path = Path::new(path.as_str());
        let bytes = std::fs::read(path)?;
        let text = std::str::from_utf8(&bytes)?.replace("\r\n", "\n");
        let snapshot = analysis
            .file_text(file_id)
            .map_err(|_| anyhow::anyhow!("Rust input query canceled"))?;
        if text != snapshot.as_ref() {
            bail!("Rust input changed while loading: {}", path.display());
        }
        pins.insert(
            path.to_str().context("Non-Unicode source path")?.to_owned(),
            format!("{:x}", Sha256::digest(&bytes)),
        );
    }
    Ok(())
}

fn main() {
    let result = (|| -> Result<Response> {
        let arguments: Vec<_> = std::env::args_os().collect();
        if arguments.len() != 2 {
            bail!("Expected one Rust source request document");
        }
        let request: Request = serde_json::from_slice(&std::fs::read(&arguments[1])?)?;
        analyze(request)
    })();
    match result {
        Ok(response) => {
            let code = if response.status == "ready" { 0 } else { 2 };
            match serde_json::to_string(&response) {
                Ok(json) => println!("{json}"),
                Err(error) => {
                    eprintln!("{error}");
                    std::process::exit(2);
                }
            }
            std::process::exit(code);
        }
        Err(error) => {
            eprintln!("{error:#}");
            std::process::exit(2);
        }
    }
}
