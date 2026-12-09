mod reader;

pub use reader::SerzReader;

#[derive(Debug, PartialEq, Clone)]
pub struct SerzPreamble {
    pub flag: u8,
    pub val: u32,
}

#[derive(Debug, PartialEq, Clone)]
pub enum SerzNode {
    Element {
        name: String,
        id: u32,
        version: u32,
        children: Vec<SerzNode>,
    },
    Property {
        name: String,
        type_name: String,
        value: String,
        alt_encoding: Option<String>,
    },
    Array {
        name: String,
        type_name: String,
        values: Vec<String>,
    },
    Reference {
        name: String,
        target_id: u32,
    },
    Blob {
        data: Vec<u8>,
    },
    Nil,
    Directive {
        flag: u8,
        val: u32,
    },
}

#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub(super) struct SerzTokenKey {
    pub opcode: u8,
    pub name: String,
    pub type_name: String,
}
