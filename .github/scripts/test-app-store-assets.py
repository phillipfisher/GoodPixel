import importlib.util
from pathlib import Path
import unittest
s=importlib.util.spec_from_file_location("assets",Path(__file__).with_name("app-store-assets.py"));m=importlib.util.module_from_spec(s);s.loader.exec_module(m)
class Tests(unittest.TestCase):
    def test_assets_present(self):
        self.assertEqual(len(m.load_assets()),13)
        self.assertEqual(sum(a["device"]=="ipad" for a in m.load_assets()),5)
        self.assertEqual(sum(a["device"]=="promo" for a in m.load_assets()),1)
        self.assertEqual(sum(a["device"]=="search" for a in m.load_assets()),1)
    def test_search_and_header_are_separate(self):
        assets=m.load_assets()
        search=next(a for a in assets if a["device"]=="search")
        header=next(a for a in assets if a["device"]=="promo")
        group="IOS_CREATIVE"
        ref={"imageSpecs":[
            {"specId":"search","dimensions":{"minWidth":1920,"maxWidth":3840,"minHeight":1280,"maxHeight":2560},"fileExtensions":["png"],"maxFileSize":10000000},
            {"specId":"universal","dimensions":{"minWidth":5244,"maxWidth":5244,"minHeight":2950,"maxHeight":2950},"fileExtensions":["png"],"maxFileSize":10000000}],
            "features":[{"featureId":"APP_STORE_VERSIONS","placementPolicies":[{"placementType":p,"groupLimits":[{"groupIds":[group],"maxCount":1}]} for p in (m.HEADER,m.SEARCH_RESULTS)]}],
            "placementProfileGroups":[{"placementProfileGroupId":group,"platform":"IOS"}],
            "placementTypes":[{"placementTypeId":p,"acceptsAssetCategories":[m.CREATIVE_CAT],"specMappings":[{"placementGroupId":group,"specs":["search","universal"]}]} for p in (m.HEADER,m.SEARCH_RESULTS)]}
        self.assertEqual(m.targets(ref,search),[(m.SEARCH_RESULTS,group,{"search"},1)])
        self.assertEqual(m.targets(ref,header),[(m.HEADER,group,{"universal"},1)])
        ref["placementTypes"]=[t for t in ref["placementTypes"] if t["placementTypeId"]!=m.SEARCH_RESULTS]
        with self.assertRaises(ValueError): m.targets(ref,search)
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
    def test_ipad_spec_routing(self):
        a=next(a for a in m.load_assets() if a["device"]=="ipad")
        groups=["IPHONE_DYNAMIC_ISLAND_MEDIUM_PROFILE","IPAD_LARGE_PROFILE","IPAD_SMALL_PROFILE"]
        dim={"minWidth":2048,"maxWidth":2048,"minHeight":2732,"maxHeight":2732}
        ref={"imageSpecs":[{"specId":"ipad-spec","dimensions":dim,"fileExtensions":["png"],"maxFileSize":10000000}],
             "features":[{"featureId":"APP_STORE_VERSIONS","placementPolicies":[{"placementType":m.SCREEN,"groupLimits":[{"groupIds":groups,"maxCount":10}]}]}],
             "placementProfileGroups":[],
             "placementTypes":[{"placementTypeId":m.SCREEN,"acceptsAssetCategories":[m.SCREEN_CAT],"specMappings":[{"placementGroupId":g,"specs":["ipad-spec"]} for g in groups]}]}
        self.assertEqual(m.targets(ref,a),[(m.SCREEN,"IPAD_LARGE_PROFILE",{"ipad-spec"},10)])
        ref["placementTypes"][0]["specMappings"]=ref["placementTypes"][0]["specMappings"][:1]
        with self.assertRaises(ValueError): m.targets(ref,a)
    def test_upload_requires_exact_ranges(self):
        with self.assertRaises(ValueError): m.upload_parts(b'123',[{'offset':0,'length':2}])
    def test_relationship_payload(self):
        self.assertEqual(m.relationship('images','x'),{'data':{'type':'images','id':'x'}})
if __name__=='__main__':unittest.main()

