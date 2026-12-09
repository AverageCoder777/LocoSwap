use serde::Serialize;
use std::collections::BTreeMap;
use crate::serz::{SerzNode, SerzReader};

fn norm(name: &str) -> String { name.replace("::", "-") }

#[derive(Serialize, Clone)]
#[serde(rename_all = "camelCase")]
pub struct ReskinMetadata {
    pub provider: String,
    pub product: String,
    pub blueprint_id: String,
}

#[derive(Serialize, Clone)]
#[serde(rename_all = "camelCase")]
pub struct CargoMetadata {
    pub capacity: String,
    pub alt_encoding: String,
}

#[derive(Serialize, Clone)]
#[serde(rename_all = "camelCase")]
pub struct VehicleMetadata {
    pub blueprint_kind: String,
    pub name: String,
    pub display_name: BTreeMap<String, String>,
    pub preferred_display_name: String,
    pub length: f64,
    pub entity_count: usize,
    pub cargo: Vec<CargoMetadata>,
    pub numbering_list_path: String,
    pub is_reskin: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub reskin: Option<ReskinMetadata>,
}

fn is_blueprint_name(name: &str) -> bool {
    matches!(name, "cEngineBlueprint" | "cWagonBlueprint" | "cTenderBlueprint" | "cReskinBlueprint")
}

fn blueprint_kind_name(name: &str) -> &'static str {
    match name {
        "cEngineBlueprint" => "Engine",
        "cWagonBlueprint" => "Wagon",
        "cTenderBlueprint" => "Tender",
        "cReskinBlueprint" => "Reskin",
        _ => "Unknown",
    }
}

fn find_blueprint(node: &SerzNode) -> Option<SerzNode> {
    match node {
        SerzNode::Element { name, .. } if is_blueprint_name(name) => Some(node.clone()),
        SerzNode::Element { children, .. } => children.iter().find_map(find_blueprint),
        _ => None,
    }
}

fn find_element(node: &SerzNode, name: &str) -> Option<SerzNode> {
    match node {
        SerzNode::Element { name: n, .. } if norm(n) == name => Some(node.clone()),
        SerzNode::Element { children, .. } => children.iter().find_map(|c| find_element(c, name)),
        _ => None,
    }
}

fn count_elements(node: &SerzNode, name: &str) -> usize {
    match node {
        SerzNode::Element { name: n, children, .. } => {
            let self_count = if norm(n) == name { 1 } else { 0 };
            self_count + children.iter().map(|c| count_elements(c, name)).sum::<usize>()
        }
        _ => 0,
    }
}

fn find_direct_property<'a>(elem: &'a SerzNode, name: &str) -> Option<&'a SerzNode> {
    if let SerzNode::Element { children, .. } = elem {
        for c in children {
            if let SerzNode::Property { name: n, .. } = c {
                if n == name {
                    return Some(c);
                }
            }
        }
    }
    None
}

fn find_descendant_property(node: &SerzNode, name: &str) -> Option<String> {
    match node {
        SerzNode::Property { name: n, value, .. } if n == name => Some(value.clone()),
        SerzNode::Element { children, .. } => children.iter().find_map(|c| find_descendant_property(c, name)),
        _ => None,
    }
}

fn find_localisation(node: &SerzNode) -> Option<SerzNode> {
    find_element(node, "Localisation-cUserLocalisedString")
}

fn preferred_display_name(language: &str, entries: &[(String, String)]) -> String {
    let lang = if language.is_empty() { "en" } else { language };
    let preferred_name = match lang {
        "en" => "English",
        "fr" => "French",
        "it" => "Italian",
        "de" => "German",
        "es" => "Spanish",
        "nl" => "Dutch",
        "pl" => "Polish",
        "ru" => "Russian",
        _ => lang,
    };
    let preferred_key = if entries.iter().any(|(k, _)| k == preferred_name) {
        preferred_name.to_string()
    } else if entries.iter().any(|(k, _)| k.eq_ignore_ascii_case(lang)) {
        entries.iter().map(|(k, _)| k.clone()).find(|k| k.eq_ignore_ascii_case(lang)).unwrap_or_default()
    } else {
        preferred_name.to_string()
    };

    if let Some((_, v)) = entries.iter().find(|(k, _)| *k == preferred_key) {
        if !v.is_empty() {
            return v.clone();
        }
    }
    for (k, v) in entries {
        if k == "Other" || k == "Key" {
            continue;
        }
        if !v.is_empty() {
            return v.clone();
        }
    }
    String::new()
}

pub fn parse_vehicle_bytes(data: &[u8], language: &str) -> Result<VehicleMetadata, String> {
    let mut reader = SerzReader::new(data);
    let root = reader.parse().map_err(|e| e)?;
    extract_from_node(&root, language)
}

pub fn extract_from_node(root: &SerzNode, language: &str) -> Result<VehicleMetadata, String> {
    let blueprint = find_blueprint(root).ok_or_else(|| "not a vehicle blueprint".to_string())?;
    let bp_name = match &blueprint {
        SerzNode::Element { name, .. } => name.clone(),
        _ => return Err("invalid blueprint".to_string()),
    };
    let kind = blueprint_kind_name(&norm(&bp_name)).to_string();
    if kind == "Unknown" {
        return Err("not a vehicle".to_string());
    }

    let name = find_direct_property(&blueprint, "Name")
        .and_then(|p| if let SerzNode::Property { value, .. } = p { Some(value.clone()) } else { None })
        .unwrap_or_default();

    let mut display_entries: Vec<(String, String)> = Vec::new();
    let mut display_map: BTreeMap<String, String> = BTreeMap::new();
    if let Some(loc) = find_localisation(root) {
        if let SerzNode::Element { children, .. } = &loc {
            for c in children {
                if let SerzNode::Property { name: n, value, .. } = c {
                    display_entries.push((n.clone(), value.clone()));
                    display_map.insert(n.clone(), value.clone());
                }
            }
        }
    }
    let preferred = preferred_display_name(language, &display_entries);

    let length = find_descendant_property(root, "CollisionLength")
        .and_then(|v| v.parse::<f64>().ok())
        .unwrap_or(0.0);

    let entity_count = count_elements(root, "cEntityContainerBlueprint-sChild");

    let mut cargo = Vec::new();
    if let Some(cargo_def) = find_element(root, "CargoDef") {
        if let SerzNode::Element { children, .. } = &cargo_def {
            for child in children {
                if let SerzNode::Element { .. } = child {
                    let cap_prop = find_direct_property(child, "Capacity");
                    let (capacity, alt) = if let Some(SerzNode::Property { value, alt_encoding, .. }) = cap_prop {
                        (value.clone(), alt_encoding.clone().unwrap_or_else(|| "0000000000000000".to_string()))
                    } else {
                        ("0".to_string(), "0000000000000000".to_string())
                    };
                    cargo.push(CargoMetadata { capacity, alt_encoding: alt });
                }
            }
        }
    }

    let mut numbering_list_path = String::new();
    if let Some(nl) = find_element(root, "NumberingList") {
        if let Some(csv) = find_element(&nl, "cCSVContainer") {
            if let Some(v) = find_descendant_property(&csv, "CsvFile") {
                numbering_list_path = v;
            }
        }
    }

    let mut is_reskin = false;
    let mut reskin = None;
    if norm(&bp_name) == "cReskinBlueprint" {
        is_reskin = true;
        let provider = find_element(root, "ReskinAssetBpId")
            .and_then(|e| find_descendant_property(&e, "Provider"))
            .unwrap_or_default();
        let product = find_element(root, "ReskinAssetBpId")
            .and_then(|e| find_descendant_property(&e, "Product"))
            .unwrap_or_default();
        let blueprint_id = find_element(root, "ReskinAssetBpId")
            .and_then(|e| find_descendant_property(&e, "BlueprintID"))
            .unwrap_or_default();
        reskin = Some(ReskinMetadata { provider, product, blueprint_id });
    }

    let preferred_final = if preferred.is_empty() { name.clone() } else { preferred };

    Ok(VehicleMetadata {
        blueprint_kind: kind,
        name,
        display_name: display_map,
        preferred_display_name: preferred_final,
        length,
        entity_count,
        cargo,
        numbering_list_path,
        is_reskin,
        reskin,
    })
}



#[cfg(test)]
mod tests {
    use super::*;
    use std::fs;

    #[test]
    fn invalid_bytes() {
        let r = parse_vehicle_bytes(b"not a serz", "en");
        assert!(r.is_err());
    }

    #[test]
    fn sample_engine_if_present() {
        let path = r"X:\SteamLibrary\steamapps\common\RailWorks\Assets\3DZUG\3dz_ICE1\RailVehicles\electric\ICE1_401.bin";
        if !std::path::Path::new(path).exists() {
            return;
        }
        let data = fs::read(path).unwrap();
        let meta = parse_vehicle_bytes(&data, "en").unwrap();
        assert_eq!(meta.blueprint_kind, "Engine");
        assert!(!meta.display_name.is_empty());
    }
}
