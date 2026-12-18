import importlib.util
from pathlib import Path
import unittest
s=importlib.util.spec_from_file_location("assets",Path(__file__).with_name("app-store-assets.py"));m=importlib.util.module_from_spec(s);s.loader.exec_module(m)
class Tests(unittest.TestCase):
    def test_assets_present(self):
        self.assertEqual(len(m.load_assets()),7)
    def test_spec_routing(self):
        a=m.load_assets()[0]
        dim={'minWidth':1206,'maxWidth':1206,'minHeight':2622,'maxHeight':2622}
        g='IPHONE_DYNAMIC_ISLAND_MEDIUM_PROFILE'
        ref={'imageSpecs':[{'specId':'spec','dimensions':dim,'fileExtensions':['.png'],'maxFileSize':10000000}],
             'features':[{'featureId':'APP_STORE_VERSIONS','placementPolicies':[{'placementType':m.SCREEN,'groupLimits':[{'groupIds':[g],'maxCount':10}]}]}],
             'placementProfileGroups':[{'placementProfileGroupId':g,'platform':'IPHONE_APP_STORE'}],
             'placementTypes':[{'placementTypeId':m.SCREEN,'acceptsAssetCategories':[m.SCREEN_CAT],'specMappings':[{'placementGroupId':g,'specs':['spec']}]}]}
        self.assertEqual(m.targets(ref,a),[(m.SCREEN,g,{'spec'},10)])
        ref['placementTypes'][0]['specMappings']=[]
        with self.assertRaises(ValueError): m.targets(ref,a)
    def test_upload_requires_exact_ranges(self):
        with self.assertRaises(ValueError): m.upload_parts(b'123',[{'offset':0,'length':2}])
    def test_relationship_payload(self):
        self.assertEqual(m.relationship('images','x'),{'data':{'type':'images','id':'x'}})
if __name__=='__main__':unittest.main()
